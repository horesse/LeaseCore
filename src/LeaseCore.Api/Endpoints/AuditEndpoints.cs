using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>CMN-3: the journal page. Staff only, a partner has no access to the audit (ORG-8).</summary>
[Tags("Audit")]
public static class AuditEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/audit")]
    [Authorize(Policy = Policies.Staff)]
    public static Task<AuditPage> Search(
        AuditLog log, string? entity, long? entityId, string? user, string? correlationId, DateOnly? from, DateOnly? to,
        int? page, int? pageSize, CancellationToken ct) =>
        log.SearchAsync(new AuditFilter(entity, entityId, user, correlationId, from, to), page ?? 1, pageSize ?? 50, ct);
}
