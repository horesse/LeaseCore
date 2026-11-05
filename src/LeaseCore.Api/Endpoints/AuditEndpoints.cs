using LeaseCore.Documents;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>CMN-3, design A10: the journal page. Staff only, a partner has no access to the audit (ORG-8).</summary>
[Tags("Audit")]
public static class AuditEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/audit")]
    [Authorize(Policy = Policies.AuditRead)]
    public static Task<AuditPage> Search(
        AuditLog log, string? entity, long? entityId, string? user, string? correlationId, DateOnly? from, DateOnly? to,
        AuditSection? section, AuditAction? action, string? search, int? page, int? pageSize, CancellationToken ct) =>
        log.SearchAsync(new AuditFilter(entity, entityId, user, correlationId, from, to, section, action, search), page ?? 1, pageSize ?? 50, ct);

    /// <summary>Design A10 «Кто»: who changed something in the last 90 days.</summary>
    [NonTransactional]
    [WolverineGet("/api/audit/users")]
    [Authorize(Policy = Policies.AuditRead)]
    public static Task<IReadOnlyList<AuditUserDto>> Users(AuditLog log, CancellationToken ct) => log.UsersAsync(90, ct);

    /// <summary>Design A10 «Экспорт в Excel»: the entries of the filter, as the page shows them.</summary>
    [NonTransactional]
    [WolverineGet("/api/audit/export")]
    [Authorize(Policy = Policies.AuditRead)]
    public static async Task<IResult> Export(
        AuditLog log, HttpContext http, TimeProvider clock, string? entity, long? entityId, string? user, string? correlationId, DateOnly? from,
        DateOnly? to, AuditSection? section, AuditAction? action, string? search, CancellationToken ct)
    {
        var rows = await log.ExportAsync(
            new AuditFilter(entity, entityId, user, correlationId, from, to, section, action, search), XlsxExport<AuditEntryDto>.MaxRows, ct);
        var export = new XlsxExport<AuditEntryDto>()
            .Column("Когда", e => e.OccurredAt, at => TimeZoneInfo.ConvertTime(at, clock.LocalTimeZone), XlsxFormat.DateTime, 18)
            .Column("Кто", e => e.UserName, width: 24)
            .Column("Раздел", e => e.Section, SectionLabel, width: 16)
            .Column("Что сделано", e => e.What, width: 36)
            .Column("Подробности", e => e.Detail, width: 60)
            .Column("Откуда", e => e.IpAddress, width: 16);
        return export.File(http, "Журнал изменений", rows, DateOnly.FromDateTime(clock.GetLocalNow().Date));
    }

    /// <summary>The section as the filter names it.</summary>
    private static string SectionLabel(AuditSection section) => section switch
    {
        AuditSection.SignIn => "Вход",
        AuditSection.Accounts => "Учётные записи",
        AuditSection.Roles => "Роли",
        AuditSection.Access => "Доступ",
        AuditSection.Structure => "Структура",
        AuditSection.Parties => "Лица",
        AuditSection.Applications => "Заявления",
        AuditSection.Contracts => "Договоры",
        AuditSection.Payments => "Платежи",
        AuditSection.Products => "Продукты",
        AuditSection.Reference => "НСИ",
        AuditSection.Informing => "Информирование",
        _ => "Прочее",
    };
}
