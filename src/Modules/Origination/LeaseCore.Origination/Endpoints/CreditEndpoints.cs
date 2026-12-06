using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Credit;
using LeaseCore.Origination.Domain;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Origination.Endpoints;

public sealed record CreditQueueRow(
    long ApplicationId, string Number, string? Client, string Product, string? Currency, decimal Financing, int? Score,
    decimal? Exposure, bool RequiresVote, int Votes, DateTimeOffset? ClosesAt, string? Protocol, ApplicationStatus Status);

public sealed record CreditQueue(IReadOnlyList<CreditQueueRow> Items, int Page, int Total, int PageSize);

public sealed record CreditVoteView(CreditVoteChoice Choice, string Reason, string? Conditions, string? Member, DateTimeOffset At);

public sealed record CreditDossier(
    CreditQueueRow Application, CreditRoute? Route, CreditAssessment? Assessment, int? Quorum, bool Remote,
    IReadOnlyList<CreditVoteView> Votes, bool CanAssess, bool CanOpen, bool CanVote, bool CanResolve);

[Tags("Credit")]
[MartenStore(typeof(IOriginationStore))]
public static class CreditEndpoints
{
    [WolverineGet("/api/credit/queue")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<CreditQueue> Queue(
        IQuerySession session, UnitScope scope, int? page, string? q, bool? resolved, CancellationToken ct)
    {
        const int size = 25;
        var query = session.Query<Application>().VisibleTo(scope);
        query = resolved == true ? query.Where(a => a.Credit.Resolution != null) : query.Where(a => a.Status == ApplicationStatus.UnderReview);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(a => a.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (a.ClientName != null && a.ClientName.Contains(term, StringComparison.OrdinalIgnoreCase)));
        }
        var total = await query.CountAsync(ct);
        var current = Math.Clamp(page ?? 1, 1, Math.Max(1, (total + size - 1) / size));
        var items = await query.OrderByDescending(a => a.Id).Skip((current - 1) * size).Take(size).ToListAsync(ct);
        return new(items.Select(Row).ToList(), current, total, size);
    }

    [WolverineGet("/api/credit/routes")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IReadOnlyList<CreditRoute>> Routes(IQuerySession session, long? productId, CancellationToken ct)
    {
        var routes = session.Query<CreditRoute>();
        return await routes.Where(r => productId == null || r.ProductId == productId)
            .OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.Id).Take(100).ToListAsync(ct);
    }

    [WolverinePost("/api/credit/routes")]
    [Authorize(Policy = Policies.ProductWrite)]
    public static async Task<CreditRoute> PublishRoute(
        CreditRouteRequest request, IDocumentSession session, IMessageBus bus, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var currency = request.Currency?.Trim().ToUpperInvariant();
        if (request.ProductId <= 0 || currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper)
            || request.ManagerLimit < 0 || request.GroupLimit <= 0 || request.ManagerLimit > request.GroupLimit
            || request.GroupLimit >= 10_000_000_000_000_000m || request.MinimumScore is < 0 or > 100 || request.Quorum is < 2 or > 15
            || request.EffectiveFrom < DateOnly.FromDateTime(clock.GetLocalNow().Date))
            throw new DomainException("Проверьте продукт, дату начала, валюту, лимиты, минимальный скоринг и кворум от 2 до 15.");
        var product = await bus.InvokeAsync<ActiveProductVersion>(new GetActiveProductVersion(request.ProductId, request.EffectiveFrom), ct);
        if (product.ProductVersionId is null)
            throw new DomainException("На эту дату у продукта должна быть действующая версия.");

        if (await session.Query<CreditRoute>().AnyAsync(r => r.ProductId == request.ProductId && r.Currency == currency && r.EffectiveFrom == request.EffectiveFrom, ct))
            throw new ConflictException("На эту дату уже опубликована редакция лимитов.");
        var route = new CreditRoute(await session.NextIdAsync(OriginationModule.CreditRouteIds, ct), request.ProductId, request.EffectiveFrom,
            currency, request.ManagerLimit, request.GroupLimit, request.MinimumScore, request.Quorum,
            Name(http), clock.GetUtcNow());
        session.Insert(route);
        return route;
    }

    [WolverineGet("/api/credit/applications/{id:long}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<CreditDossier> Get(long id, IQuerySession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var application = await session.LoadAsync<Application>(ModuleEventStore.StreamKey(id), ct);
        return Dossier(Visible(application, scope), http, clock.GetUtcNow());
    }

    [WolverinePost("/api/credit/applications/{id:long}/assessment")]
    [Authorize(Policy = Policies.ApplicationApprove)]
    public static async Task<CreditDossier> Assess(
        long id, CreditAssessment request, IDocumentSession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(id), ct);
        var application = ForReview(stream.Aggregate, scope);
        if (application.Credit.Voting is not null) throw new ConflictException("Оценка зафиксирована при открытии голосования.");
        var at = clock.GetUtcNow();
        var assessed = new CreditAssessed(request.Validated(), User(http), at);
        stream.AppendOne(assessed);
        return Dossier(application.After(assessed), http, at);
    }

    [WolverinePost("/api/credit/applications/{id:long}/voting")]
    [Authorize(Policy = Policies.ApplicationApprove)]
    public static async Task<CreditDossier> OpenVote(
        long id, OpenCreditVoteRequest request, IDocumentSession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(id), ct);
        var application = ForReview(stream.Aggregate, scope);
        var now = clock.GetUtcNow();
        if (application.Credit.Assessment is null) throw new ConflictException("До открытия голосования запишите оценку риска.");
        if (application.Credit.Voting?.ClosesAt > now) throw new ConflictException("Голосование уже открыто.");
        var quorum = application.Credit.Voting?.Quorum ?? application.Credit.Route?.Quorum ?? request.Quorum ?? 0;
        if (quorum is < 2 or > 15 || request.ClosesAt <= now || request.ClosesAt > now.AddDays(30))
            throw new DomainException("Укажите кворум от 2 до 15 и дату закрытия в пределах 30 дней.");
        var opened = new CreditVotingOpened(request.ClosesAt, quorum, request.Remote, User(http), now);
        stream.AppendOne(opened);
        return Dossier(application.After(opened), http, now);
    }

    [WolverinePost("/api/credit/applications/{id:long}/votes")]
    [Authorize(Policy = Policies.ApplicationApprove)]
    public static async Task<CreditDossier> Vote(
        long id, CreditVoteRequest request, IDocumentSession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(id), ct);
        var application = ForReview(stream.Aggregate, scope);
        var now = clock.GetUtcNow();
        var actor = User(http);
        SeparationOfDuties.Of(http).Ensure(actor.Subject, application.Authors, "Автор заявления не голосует по нему.");
        if (application.Credit.Voting is not { } voting || voting.ClosesAt <= now || application.Credit.Votes.Any(v => v.By.Subject == actor.Subject))
            throw new ConflictException("Голосование закрыто или ваш голос уже записан.");
        if (!Enum.IsDefined(request.Choice) || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000
            || request.Conditions?.Length > 1000 || request.Choice == CreditVoteChoice.Conditional && string.IsNullOrWhiteSpace(request.Conditions))
            throw new DomainException("Укажите голос, обоснование и, при условном одобрении, условия.");
        var vote = new CreditVoteCast(request.Choice, request.Reason.Trim(), request.Conditions?.Trim(), actor, now);
        stream.AppendOne(vote);
        return Dossier(application.After(vote), http, now);
    }

    [WolverinePost("/api/credit/applications/{id:long}/resolution")]
    [Authorize(Policy = Policies.ApplicationApprove)]
    public static async Task<(CreditDossier, OutgoingMessages)> Resolve(
        long id, CreditResolutionRequest request, IDocumentSession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(id), ct);
        var application = ForReview(stream.Aggregate, scope);
        var now = clock.GetUtcNow();
        var actor = User(http);
        SeparationOfDuties.Of(http).Ensure(actor.Subject, application.Authors, "Автор заявления не утверждает решение по нему.");
        var resolution = application.Credit.Resolve(application, request, actor, now);
        object status = resolution.Approved ? application.Approve(actor, resolution.Protocol, now) : application.Reject(actor, resolution.Protocol, now);
        object message = resolution.Approved
            ? new ApplicationApproved(application.Id, application.Number, application.ClientId, application.OwnerUnitId, now, actor.Subject, actor.Name)
            : new ApplicationRejected(application.Id, application.Number, resolution.Protocol, false, actor.Subject, actor.Name, now);
        stream.AppendOne(resolution);
        stream.AppendOne(status);
        return (Dossier(application.After(resolution, status), http, now), [message]);
    }

    private static Application Visible(Application? application, UnitScope scope) =>
        application is not null && scope.Sees(application) ? application : throw new NotFoundException("Заявление не найдено или недоступно.");

    private static Application ForReview(Application? application, UnitScope scope)
    {
        var visible = Visible(application, scope);
        scope.EnsureWritable(visible.OwnerUnitPath);
        if (visible.Status != ApplicationStatus.UnderReview)
            throw new ConflictException("Операция доступна для заявления на рассмотрении.");
        return visible;
    }

    private static string Name(HttpContext http) => http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name ?? "Сотрудник";

    private static Actor User(HttpContext http) => new(http.User.FindFirst("sub")?.Value ?? throw new ForbiddenException("Укажите учётную запись."), Name(http));

    private static CreditQueueRow Row(Application a) =>
        new(a.Id, a.Number, a.ClientName, a.ProductName, a.Currency, (a.TotalCost ?? 0) * (1 - (a.Document.Terms?.AdvancePercent ?? 0) / 100),
            a.Credit.Assessment?.Assessment.Score, a.Credit.Assessment is null ? null : a.Credit.Exposure(a), a.Credit.RequiresVote(a),
            a.Credit.Votes.Count, a.Credit.Voting?.ClosesAt, a.Credit.Resolution?.Protocol, a.Status);

    private static CreditDossier Dossier(Application a, HttpContext http, DateTimeOffset now)
    {
        var credit = a.Credit;
        var editing = a.Status == ApplicationStatus.UnderReview && RecordActions.May(http, Policies.ApplicationApprove, a.OwnerUnitPath);
        var subject = CallerAccess.Of(http).Subject;
        var independent = editing && SeparationOfDuties.Of(http).Allows(subject, a.Authors);
        var approvals = credit.Votes.Count(v => v.Choice != CreditVoteChoice.Reject);
        return new(Row(a), credit.Route, credit.Assessment?.Assessment, credit.Voting?.Quorum, credit.Voting?.Remote ?? false,
            credit.Votes.Select(v => new CreditVoteView(v.Choice, v.Reason, v.Conditions, v.By.Name, v.At)).ToList(),
            editing && credit.Voting is null,
            editing && credit.Assessment is not null && !(credit.Voting?.ClosesAt > now),
            independent && credit.Voting?.ClosesAt > now && !credit.Votes.Any(v => v.By.Subject == subject),
            independent && credit.Voting is { } voting && credit.Votes.Count >= voting.Quorum && approvals * 2 != credit.Votes.Count
                && (approvals * 2 < credit.Votes.Count || !credit.ExceedsLimit(a)));
    }
}
