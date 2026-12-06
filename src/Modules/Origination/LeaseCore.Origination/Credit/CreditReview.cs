using System.ComponentModel;
using LeaseCore.Origination.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Origination.Credit;

public sealed record CreditRoute(
    long Id, long ProductId, DateOnly EffectiveFrom, string Currency, decimal ManagerLimit, decimal GroupLimit, int MinimumScore,
    int Quorum, string PublishedBy, DateTimeOffset PublishedAt);

public sealed record CreditRouteRequest(
    long ProductId, DateOnly EffectiveFrom, string Currency, decimal ManagerLimit, decimal GroupLimit, int MinimumScore, int Quorum);

public sealed record CreditAssessment(
    decimal GroupExposure, int Solvency, int PaymentHistory, int Collateral, int BusinessRisk, string Rationale)
{
    public int Score => Solvency + PaymentHistory + Collateral + BusinessRisk;

    public CreditAssessment Validated()
    {
        if (GroupExposure < 0 || GroupExposure >= 10_000_000_000_000_000m || GroupExposure != decimal.Round(GroupExposure, 2)
            || Solvency is < 0 or > 25 || PaymentHistory is < 0 or > 25 || Collateral is < 0 or > 25 || BusinessRisk is < 0 or > 25
            || string.IsNullOrWhiteSpace(Rationale) || Rationale.Length > 2000)
        {
            throw new DomainException("Укажите подтверждённую сумму риска, обоснование и от 0 до 25 баллов по каждому фактору.");
        }
        return this with { Rationale = Rationale.Trim() };
    }
}

public enum CreditVoteChoice { Approve = 1, Conditional, Reject }

public sealed record OpenCreditVoteRequest(DateTimeOffset ClosesAt, int? Quorum, bool Remote);

public sealed record CreditVoteRequest(CreditVoteChoice Choice, string Reason, string? Conditions);

public sealed record CreditResolutionRequest(string Protocol, bool ConditionsVerified);

[Description("Записана оценка кредитного риска")]
public sealed record CreditAssessed(CreditAssessment Assessment, Actor By, DateTimeOffset At);

[Description("Открыто голосование кредитного комитета")]
public sealed record CreditVotingOpened(DateTimeOffset ClosesAt, int Quorum, bool Remote, Actor By, DateTimeOffset At);

[Description("Записан голос члена кредитного комитета")]
public sealed record CreditVoteCast(CreditVoteChoice Choice, string Reason, string? Conditions, Actor By, DateTimeOffset At);

[Description("Оформлено решение кредитного комитета")]
public sealed record CreditResolved(string Protocol, bool Approved, Actor By, DateTimeOffset At);

public sealed class CreditReview
{
    public CreditRoute? Route { get; set; }
    public CreditAssessed? Assessment { get; set; }
    public CreditVotingOpened? Voting { get; set; }
    public List<CreditVoteCast> Votes { get; set; } = [];
    public CreditResolved? Resolution { get; set; }

    public decimal Exposure(Application application) =>
        (Assessment?.Assessment.GroupExposure ?? 0) + (application.TotalCost ?? 0) * (1 - (application.Document.Terms?.AdvancePercent ?? 0) / 100);

    public bool RequiresVote(Application application) =>
        Voting is not null || application.Document.Leaseback is not null || Route is { } route && (Assessment is null || application.Currency != route.Currency
            || Exposure(application) > route.ManagerLimit || Assessment.Assessment.Score < route.MinimumScore);

    public bool ExceedsLimit(Application application) => Route is { } route && Assessment is not null && Exposure(application) > route.GroupLimit;

    public CreditResolved Resolve(Application application, CreditResolutionRequest request, Actor actor, DateTimeOffset now)
    {
        if (Voting is not { } voting || Resolution is not null || application.Status != ApplicationStatus.UnderReview || Votes.Count < voting.Quorum)
            throw new ConflictException("Решение доступно после достижения кворума по заявлению на рассмотрении.");
        if (string.IsNullOrWhiteSpace(request.Protocol) || request.Protocol.Length > 500)
            throw new DomainException("Укажите номер и основание протокола.");
        var approvals = Votes.Count(v => v.Choice != CreditVoteChoice.Reject);
        var rejections = Votes.Count - approvals;
        if (approvals == rejections) throw new ConflictException("Решение требует большинства голосов.");
        var approved = approvals > rejections;
        if (approved && ExceedsLimit(application)) throw new ConflictException("Суммарный риск превышает лимит группы.");
        if (approved && Votes.Any(v => v.Choice == CreditVoteChoice.Conditional) && !request.ConditionsVerified)
            throw new DomainException("Подтвердите выполнение условий одобрения.");
        return new(request.Protocol.Trim(), approved, actor, now);
    }
}
