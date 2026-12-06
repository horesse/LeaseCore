using FluentValidation;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints.Access;

public sealed record RegisterPrivacyRequest(PrivacyRequestKind Kind, string IntakeReference, string VerificationReference, DateOnly ReceivedOn);

public sealed record CompletePrivacyRequest(
    PrivacyRequestOutcome Outcome, string DecisionReference, string ReplyReference, IReadOnlyList<PrivacyLocationReview> Locations);

public sealed record ErasePrivacyCopies(string ApprovalReference);

public sealed class RegisterPrivacyRequestValidator : AbstractValidator<RegisterPrivacyRequest>
{
    public RegisterPrivacyRequestValidator()
    {
        RuleFor(r => r.Kind).IsInEnum();
        RuleFor(r => r.IntakeReference).NotEmpty().MaximumLength(120);
        RuleFor(r => r.VerificationReference).NotEmpty().MaximumLength(120);
        RuleFor(r => r.ReceivedOn).NotEmpty();
    }
}

public sealed class CompletePrivacyRequestValidator : AbstractValidator<CompletePrivacyRequest>
{
    public CompletePrivacyRequestValidator()
    {
        RuleFor(r => r.Outcome).IsInEnum();
        RuleFor(r => r.DecisionReference).NotEmpty().MaximumLength(120);
        RuleFor(r => r.ReplyReference).NotEmpty().MaximumLength(120);
        RuleFor(r => r.Locations).Cascade(CascadeMode.Stop).NotEmpty().Must(rows => rows.Count == Enum.GetValues<PrivacyDataLocation>().Length);
        RuleForEach(r => r.Locations).NotNull().ChildRules(review =>
        {
            review.RuleFor(r => r.Location).IsInEnum();
            review.RuleFor(r => r.EvidenceReference).NotEmpty().MaximumLength(120);
        });
    }
}

public sealed class ErasePrivacyCopiesValidator : AbstractValidator<ErasePrivacyCopies>
{
    public ErasePrivacyCopiesValidator() => RuleFor(r => r.ApprovalReference).NotEmpty().MaximumLength(120);
}

[Tags("Access")]
public static class PrivacyRequestEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access/privacy-requests/{partyId:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<IReadOnlyList<PrivacyRequest>> List(
        long partyId, PartiesDbContext db, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return await db.PrivacyRequests.AsNoTracking().Where(r => r.PartyId == partyId)
            .OrderBy(r => r.ClosedAt != null).ThenBy(r => r.DueOn).ThenByDescending(r => r.Id).ToListAsync(ct);
    }

    [WolverinePost("/api/access/privacy-requests/{partyId:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyRequest> Register(
        long partyId, RegisterPrivacyRequest request, PartiesDbContext db, IMessageBus bus, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        if (request.ReceivedOn > DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
        {
            throw new DomainException("Дата обращения не может быть в будущем.");
        }

        var due = await DueAsync(request, bus, ct);
        var registered = PrivacyRequest.Register(partyId, request.Kind, request.IntakeReference, request.VerificationReference,
            request.ReceivedOn, due, clock.GetUtcNow(), PrivacySubject.Actor(http));
        db.PrivacyRequests.Add(registered);
        await db.SaveChangesAsync(ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return registered;
    }

    [WolverinePost("/api/access/privacy-requests/{partyId:long}/{id:long}/complete")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyRequest> Complete(
        long partyId, long id, CompletePrivacyRequest request, PartiesDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        var pending = await FindAsync(partyId, id, db, ct);
        pending.Complete(request.Outcome, request.DecisionReference, request.ReplyReference, request.Locations, clock.GetUtcNow(), PrivacySubject.Actor(http));
        await db.SaveChangesAsync(ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return pending;
    }

    [WolverinePost("/api/access/privacy-requests/{partyId:long}/{id:long}/erase-profile-copies")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyRequest> EraseProfileCopies(
        long partyId, long id, ErasePrivacyCopies request, PartiesDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.Database.ExecuteSqlInterpolatedAsync($"select id from parties.parties where id = {partyId} for update", ct);
        await PrivacySubject.EnsureVisibleAsync(partyId, db, http, ct);
        var pending = await FindAsync(partyId, id, db, ct);
        pending.RecordCopyErasure(request.ApprovalReference, clock.GetUtcNow(), PrivacySubject.Actor(http));
        await db.SaveChangesAsync(ct);

        // The case and both deletions commit together. The live record and financial archives keep their own rules.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            delete from parties.parties_history where id = {partyId} and sys_to < 'infinity'::timestamptz;
            select audit.delete_party_entries({partyId}, {id});
            """, ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        http.Response.Headers.CacheControl = "private, no-store";
        return pending;
    }

    private static async Task<PrivacyRequest> FindAsync(long partyId, long id, PartiesDbContext db, CancellationToken ct) =>
        await db.PrivacyRequests.SingleOrDefaultAsync(r => r.Id == id && r.PartyId == partyId, ct)
            ?? throw new NotFoundException("Обращение не найдено.");

    private static async Task<DateOnly> DueAsync(RegisterPrivacyRequest request, IMessageBus bus, CancellationToken ct)
    {
        var from = request.ReceivedOn.AddDays(1);
        var through = from.AddDays(44);
        var calendar = await bus.InvokeAsync<WorkingCalendarDto>(new GetWorkingCalendar(from, through), ct);
        bool IsWorking(DateOnly date) => date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            ? calendar.WorkingWeekends.Contains(date)
            : !calendar.Holidays.Contains(date);

        var info = request.Kind == PrivacyRequestKind.Information;
        var dates = Enumerable.Range(info ? 0 : 14, info ? 45 : 31).Select(from.AddDays).Where(IsWorking);
        return dates.Skip(info ? 4 : 0).Select(d => (DateOnly?)d).FirstOrDefault()
            ?? throw new DomainException("В производственном календаре недостаточно рабочих дней для расчёта срока.");
    }
}
