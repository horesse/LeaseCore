using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;

namespace LeaseCore.Infrastructure.Jobs;

/// <summary>
/// A background job: a Wolverine message sent on a cron schedule (<c>opts.Schedules</c>) and handled by a <c>*Handler</c>
/// of the module. The schedule runs once per cluster (Wolverine's leader picks the node), every occurrence is a durable
/// scheduled message in the PostgreSQL inbox, and CritterWatch shows the schedule, its next and last runs and the
/// failures (docs/jobs.md). The schedule belongs to no tenant: it sends a <see cref="RecurringJobTick"/>, and the tick
/// sends the job's message once for every working tenant, each with the tenant in its envelope (docs/multitenancy.md).
/// </summary>
/// <param name="Name">Schedule name, unique: <c>&lt;module&gt;-&lt;job&gt;</c>. The CritterWatch screen and the local queue use it.</param>
/// <param name="Message">The message the schedule sends; its handler does the work.</param>
/// <param name="Cron">5 fields (minute hour day month weekday) or 6 with seconds first, in <see cref="RecurringJobRegistration.TimeZoneKey"/>.</param>
/// <param name="Feature">The paid function the job belongs to: it runs only for the companies whose plan includes it.</param>
public sealed record RecurringJob(string Name, Type Message, string Cron, string? Feature = null)
{
    /// <summary>The local queue of the job's messages: one per job, so a slow job does not hold up another.</summary>
    public string Queue => $"job-{Name}";

    internal Action<WolverineOptions, TimeZoneInfo> Register { get; init; } = (_, _) => { };

    /// <summary>
    /// The companies an occurrence runs for: the working ones (<see cref="TenantState.Works"/>: not one that is being
    /// prepared, suspended or closed) whose plan includes the job's <see cref="Feature"/>.
    /// </summary>
    public IEnumerable<LeaseCoreTenant> RunsFor(TenantCatalog tenants)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        return tenants.All.Where(t => tenants.StateOf(t) is { Works: true } state && (Feature is null || state.Has(Feature)));
    }

    /// <summary>A new message of the job.</summary>
    internal Func<object> Create { get; init; } = () => throw new InvalidOperationException("The job has no message factory.");
}

/// <summary>An occurrence of a job's schedule: the job is run for every tenant by <see cref="RecurringJobTickHandler"/>.</summary>
/// <param name="Job">The job's <see cref="RecurringJob.Name"/>.</param>
public sealed record RecurringJobTick(string Job);

/// <summary>
/// Sends the job's message once per tenant; each one waits in the job's queue and runs as its tenant. A company that is
/// being prepared, suspended or closed gets none (<see cref="TenantState.Works"/>), nor one whose plan lacks the job's
/// function.
/// </summary>
public static class RecurringJobTickHandler
{
    public static async Task Handle(RecurringJobTick tick, RecurringJobRegistry registry, TenantCatalog tenants, IMessageContext bus)
    {
        ArgumentNullException.ThrowIfNull(tick);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(tenants);
        ArgumentNullException.ThrowIfNull(bus);

        // A schedule of a job that is no longer declared (switched off in the configuration) has nothing to run.
        if (registry.Jobs.FirstOrDefault(j => j.Name == tick.Job) is not { } job)
        {
            return;
        }

        foreach (var tenant in job.RunsFor(tenants))
        {
            await bus.PublishAsync(job.Create(), new DeliveryOptions { TenantId = tenant.Id });
        }
    }
}

/// <summary>Every job the modules declared. The host reads it to schedule them, an architecture test to check their handlers.</summary>
public sealed class RecurringJobRegistry
{
    private readonly List<RecurringJob> _jobs = [];

    public IReadOnlyList<RecurringJob> Jobs => _jobs;

    internal void Add(RecurringJob job)
    {
        if (_jobs.Any(j => j.Name == job.Name))
        {
            throw new InvalidOperationException($"Job {job.Name} is declared twice.");
        }

        if (_jobs.Any(j => j.Message == job.Message))
        {
            throw new InvalidOperationException($"{job.Message.FullName} already starts another job: a job has a message of its own.");
        }

        _jobs.Add(job);
    }
}

public static class RecurringJobRegistration
{
    /// <summary>Time zone of every cron expression, an IANA id. Minsk by default: the business days of the company.</summary>
    public const string TimeZoneKey = "Jobs:TimeZone";

    /// <summary>
    /// A module declares a background job: the message <typeparamref name="T"/> goes to its handler on
    /// <paramref name="cron"/>. A job that is switched off in the configuration is simply not declared; a job of a paid
    /// function (<paramref name="feature"/>, one of <c>Features</c>) runs only for the companies whose plan includes it.
    /// </summary>
    public static IHostApplicationBuilder AddRecurringJob<T>(this IHostApplicationBuilder builder, string name, string cron, string? feature = null)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(cron);

        // Parses now, so a bad expression in the configuration stops the start with the job's name in the message.
        try
        {
            _ = new CronSchedule(cron);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"Job {name}: {ex.Message}", ex);
        }

        var job = new RecurringJob(name, typeof(T), cron, feature);
        Registry(builder.Services).Add(job with
        {
            Register = (opts, zone) =>
            {
                opts.Schedules.ScheduleRecurring(name, new CronSchedule(cron, zone), _ => new RecurringJobTick(name));
                opts.PublishMessage<T>().ToLocalQueue(job.Queue).Sequential();
            },
            Create = () => new T(),
        });
        return builder;
    }

    /// <summary>The jobs declared so far; the host reads them after every module has been added.</summary>
    public static RecurringJobRegistry RecurringJobs(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return Registry(builder.Services);
    }

    /// <summary>
    /// Schedules the declared jobs. Each job has a sequential durable local queue: an occurrence that comes while the
    /// previous one still runs waits for it, and a failed one lands in the dead letters of the message store, where
    /// CritterWatch shows it.
    /// </summary>
    public static void UseLeaseCoreJobs(this WolverineOptions opts, RecurringJobRegistry registry, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(opts);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(configuration);

        var zone = configuration[TimeZoneKey] is { Length: > 0 } id ? TimeZoneInfo.FindSystemTimeZoneById(id) : Time.BusinessTime.Zone(configuration);
        foreach (var job in registry.Jobs)
        {
            job.Register(opts, zone);
        }

        // The ticks of every schedule share one durable queue of their own; a tick only sends messages, so it is quick.
        opts.PublishMessage<RecurringJobTick>().ToLocalQueue("job-ticks");
        opts.Discovery.IncludeType(typeof(RecurringJobTickHandler));
    }

    private static RecurringJobRegistry Registry(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => d.ServiceType == typeof(RecurringJobRegistry))?.ImplementationInstance is RecurringJobRegistry existing)
        {
            return existing;
        }

        var registry = new RecurringJobRegistry();
        services.AddSingleton(registry);
        return registry;
    }
}
