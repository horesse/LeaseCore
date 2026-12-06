using FluentValidation;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints.Access;

public sealed record RecordPrivacyConsent(
    string Purpose, string NoticeVersion, string EvidenceReference, DateOnly GrantedOn, DateOnly ExpiresOn);

public sealed record WithdrawPrivacyConsent(string EvidenceReference);

public sealed class RecordPrivacyConsentValidator : AbstractValidator<RecordPrivacyConsent>
{
    public RecordPrivacyConsentValidator()
    {
        RuleFor(r => r.Purpose).NotEmpty().MaximumLength(200);
        RuleFor(r => r.NoticeVersion).NotEmpty().MaximumLength(64);
        RuleFor(r => r.EvidenceReference).NotEmpty().MaximumLength(120);
        RuleFor(r => r.GrantedOn).NotEmpty();
        RuleFor(r => r.ExpiresOn).GreaterThanOrEqualTo(r => r.GrantedOn);
    }
}

public sealed class WithdrawPrivacyConsentValidator : AbstractValidator<WithdrawPrivacyConsent>
{
    public WithdrawPrivacyConsentValidator() => RuleFor(r => r.EvidenceReference).NotEmpty().MaximumLength(120);
}

[Tags("Access")]
public static class PrivacyConsentEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access/privacy-consents/{partyId:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<IReadOnlyList<PrivacyConsent>> List(long partyId, PartiesDbContext db, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return await db.PrivacyConsents.AsNoTracking().Where(c => c.PartyId == partyId).OrderByDescending(c => c.Id).ToListAsync(ct);
    }

    [WolverinePost("/api/access/privacy-consents/{partyId:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyConsent> Record(
        long partyId, RecordPrivacyConsent request, PartiesDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        if (request.GrantedOn > DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
        {
            throw new DomainException("Дата согласия не может быть в будущем.");
        }

        var consent = PrivacyConsent.Record(partyId, request.Purpose, request.NoticeVersion, request.EvidenceReference,
            request.GrantedOn, request.ExpiresOn, clock.GetUtcNow(), PrivacySubject.Actor(http));
        db.PrivacyConsents.Add(consent);
        await db.SaveChangesAsync(ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return consent;
    }

    [WolverinePost("/api/access/privacy-consents/{partyId:long}/{id:long}/withdraw")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyConsent> Withdraw(
        long partyId, long id, WithdrawPrivacyConsent request, PartiesDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        var consent = await db.PrivacyConsents.SingleOrDefaultAsync(c => c.Id == id && c.PartyId == partyId, ct)
            ?? throw new NotFoundException("Согласие не найдено.");
        consent.Withdraw(request.EvidenceReference, clock.GetUtcNow(), PrivacySubject.Actor(http));
        await db.SaveChangesAsync(ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return consent;
    }
}

internal static class PrivacySubject
{
    public static async Task EnsureVisibleAsync(long partyId, PartiesDbContext db, HttpContext http, CancellationToken ct)
    {
        var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == partyId && p.Kind != PartyKind.Organization, ct);
        if (party is null || !SensitiveDataMasking.CanReadSensitive(http, party.OwnerUnitPath.ToString()))
        {
            throw new NotFoundException("Лицо не найдено.");
        }
    }

    public static string Actor(HttpContext http) =>
        http.User.FindFirst("sub")?.Value ?? throw new ForbiddenException("Идентификатор пользователя недоступен.");
}
