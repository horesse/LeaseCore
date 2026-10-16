using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Hosting;

/// <summary>
/// What a process of the API does (docs/operations.md). One image, three roles on a stand: the migrator updates the
/// companies' databases and exits, the API answers requests, the worker consumes Kafka and runs the jobs. A developer's
/// <c>dotnet run</c> and the tests run everything in one process (<see cref="All"/>).
/// </summary>
public enum HostRole
{
    /// <summary>Everything in one process: migrates every company at start, serves HTTP, consumes Kafka, runs the jobs.</summary>
    All,

    /// <summary>Serves HTTP. Reads only the broadcast topics (the platform's changes of companies), runs no jobs, migrates nothing.</summary>
    Api,

    /// <summary>Consumes the integration events from Kafka and runs the jobs; prepares the companies the platform adds. HTTP only for health.</summary>
    Worker,

    /// <summary>Updates the schemas of every company in waves (<see cref="Persistence.MigrationWaves"/>), then exits with 0 or 1.</summary>
    Migrator,
}

public static class HostRoles
{
    /// <summary>The role of the process: <c>Host:Role</c>, <see cref="HostRole.All"/> when it is not set.</summary>
    public const string Key = "Host:Role";

    public static HostRole Of(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var value = configuration[Key];
        if (string.IsNullOrWhiteSpace(value))
        {
            return HostRole.All;
        }

        return Enum.TryParse<HostRole>(value, ignoreCase: true, out var role) && Enum.IsDefined(role)
            ? role
            : throw new InvalidOperationException($"{Key} '{value}' is not a role: all, api, worker or migrator.");
    }

    /// <summary>The process consumes the integration events of the module topics (the broadcast ones every serving process reads).</summary>
    public static bool ConsumesEvents(this HostRole role) => role is HostRole.All or HostRole.Worker;

    /// <summary>The process runs the cron schedules of the jobs.</summary>
    public static bool RunsJobs(this HostRole role) => role is HostRole.All or HostRole.Worker;

    /// <summary>The process serves the application's HTTP endpoints and the SPA.</summary>
    public static bool ServesHttp(this HostRole role) => role is HostRole.All or HostRole.Api;
}
