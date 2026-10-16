using FluentValidation;
using LeaseCore.Platform.Api.Backups;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>A full copy of a cluster (C2).</summary>
public sealed record BackupDto(string Name, string Phase, DateTimeOffset? StartedAt, DateTimeOffset? StoppedAt, bool Scheduled, string? Error)
{
    internal static BackupDto From(BackupRecord b) => new(b.Name, b.Phase, b.StartedAt, b.StoppedAt, b.Scheduled, b.Error);
}

/// <summary>The backups of a cluster now (C2, T5): see <see cref="ClusterBackupState"/>.</summary>
/// <param name="WindowFrom">The earliest moment a restore reaches.</param>
/// <param name="WindowTo">The latest: now while the WAL is archived, else the last full copy.</param>
public sealed record ClusterBackupsDto(
    string Cluster, bool Configured, string? Error, DateTimeOffset? WindowFrom, DateTimeOffset? WindowTo, DateTimeOffset? LastBackup,
    DateTimeOffset? LastFailedBackup, bool Archiving, string? ArchivingError, string? Retention, string? Schedule, DateTimeOffset? NextBackup,
    string? Destination, string? Image, int? Instances, int? ReadyInstances, IReadOnlyList<BackupDto> Backups, IReadOnlyList<RestoreDto> Restores)
{
    internal static ClusterBackupsDto From(string cluster, ClusterBackupState s, DateTimeOffset now, IEnumerable<TenantRestore> restores) => new(
        cluster, s.Configured, s.Error, s.FirstPoint, s.Configured ? s.Archiving ? now : s.LastBackup : null, s.LastBackup, s.LastFailedBackup,
        s.Archiving, s.ArchivingError, s.Retention, s.Schedule, s.NextBackup, s.Destination, s.Image, s.Instances, s.ReadyInstances,
        [.. s.Backups.Select(BackupDto.From)], [.. restores.Select(RestoreDto.From)]);
}

/// <summary>A restore of a company's database at a moment (T5, W7, C2).</summary>
/// <param name="CopyDatabase">The copy at the moment beside the company's database.</param>
/// <param name="Progress">What the recovery does now.</param>
/// <param name="KeepUntil">The copy beside, or the replaced database, is dropped after it.</param>
public sealed record RestoreDto(
    string Id, string TenantId, string Cluster, string Database, string CopyDatabase, DateTimeOffset At, RestoreMode Mode, string Reason,
    RestoreStep Step, string StepTitle, string? Progress, string? Error, int Retries, DateTimeOffset StartedAt, string StartedBy,
    DateTimeOffset UpdatedAt, DateTimeOffset? FinishedAt, DateTimeOffset? KeepUntil, DateTimeOffset? PurgedAt)
{
    internal static RestoreDto From(TenantRestore r) => new(
        r.Id, r.TenantId, r.Cluster, r.Database, r.CopyDatabase, r.At, r.Mode, r.Reason, r.Step, TenantRestore.Title(r.Step), r.Progress, r.Error,
        r.Retries, r.StartedAt, r.StartedBy, r.UpdatedAt, r.FinishedAt, r.KeepUntil, r.PurgedAt);

    /// <summary>The restore still runs or waits for a retry.</summary>
    public bool Active => Step is not (RestoreStep.Done or RestoreStep.Cancelled);
}

/// <summary>Restores the company's database as it was at <paramref name="At"/> (W7).</summary>
/// <param name="Reason">Why, for the journal.</param>
public sealed record RestoreTenantRequest(DateTimeOffset At, RestoreMode Mode, string Reason);

public sealed class RestoreTenantRequestValidator : AbstractValidator<RestoreTenantRequest>
{
    public RestoreTenantRequestValidator()
    {
        RuleFor(r => r.Mode).IsInEnum();
        RuleFor(r => r.Reason).NotEmpty().WithMessage("Укажите причину: она попадёт в журнал.").MaximumLength(500);
    }
}
