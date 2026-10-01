using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Endpoints;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Mail;
using LeaseCore.Informing.Persistence;
using LeaseCore.Informing.Planning;
using LeaseCore.Informing.Seeding;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;

namespace LeaseCore.Informing;

/// <summary>Информирование: письма клиентам по событиям договора (подписки, шаблоны, журнал писем).</summary>
public static class InformingModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "informing";

    /// <summary>The local durable queue of Informing's own commands (<see cref="LetterOccurrence"/>, <see cref="SendDueLetters"/>).</summary>
    public const string Queue = "informing";

    public static IHostApplicationBuilder AddInformingModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<InformingDbContext>(Schema);
        builder.AddFileStorage();
        builder.AddPdfConverter();
        builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.Section));
        builder.Services.AddSingleton<IMailSender, MailKitSender>();
        builder.Services.AddScoped<LetterAttachments>();
        builder.Services.AddSingleton<LetterPlanner>();
        builder.Services.AddSingleton<LetterDispatcher>();
        builder.Services.AddSingleton<InformingJob>();
        var job = builder.Configuration.GetSection(InformingJobOptions.Section).Get<InformingJobOptions>() ?? new InformingJobOptions();
        if (job.Enabled)
        {
            builder.AddRecurringJob<RunInformingJob>("informing-letters", job.Cron);
        }

        builder.Services.AddWolverineExtension<InformingQueue>();
        builder.Services.AddScoped<IModuleSeeder, InformingSeeder>();
        return builder;
    }

    public static IEndpointRouteBuilder MapInformingEndpoints(this IEndpointRouteBuilder app)
    {
        SubscriptionEndpoints.Map(app);
        TemplateEndpoints.Map(app);
        LetterEndpoints.Map(app);
        return app;
    }
}

/// <summary>
/// Informing's own commands stay in process on a durable local queue (PostgreSQL inbox): they are not integration
/// events, and local routing by convention is off (docs/kafka.md).
/// </summary>
internal sealed class InformingQueue : IWolverineExtension
{
    public void Configure(WolverineOptions options)
    {
        options.PublishMessage<LetterOccurrence>().ToLocalQueue(InformingModule.Queue);
        options.PublishMessage<SendDueLetters>().ToLocalQueue(InformingModule.Queue);
    }
}
