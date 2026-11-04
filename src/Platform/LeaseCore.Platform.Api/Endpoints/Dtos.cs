using FluentValidation;
using TenantCatalog = LeaseCore.Infrastructure.Tenancy.TenantCatalog;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Contracts;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>What a plan offers of a function.</summary>
public sealed record PlanFeatureDto(string Feature, string Name, Availability Availability, decimal? AddOnPrice);

/// <summary>A limit of a plan in words (B1, B2): <paramref name="Limit"/> is in bytes for storage and the database, <see langword="null"/> is no limit.</summary>
public sealed record PlanQuotaDto(string Resource, string Name, long? Limit, string Kind, decimal? OveragePrice);

/// <summary>A plan (B1, B2): its price, its offer of every paid function, its limits and how many companies are on it.</summary>
/// <param name="Archived">Out of sale: the companies on it stay, a new one cannot choose it.</param>
public sealed record PlanDto(
    string Code, string Name, decimal MonthlyPrice, bool PriceFrom, bool Trial, int Tenants, IReadOnlyList<PlanFeatureDto> Features,
    IReadOnlyList<PlanQuotaDto> Quotas, int GraceDays, bool Archived)
{
    internal static PlanDto From(Plan plan, int tenants) => new(
        plan.Code, plan.Name, plan.MonthlyPrice, plan.PriceFrom, plan.Trial, tenants,
        [.. FeatureCatalog.All.Select(f => (Info: f, Offer: plan.Offer(f.Code))).Select(x => new PlanFeatureDto(x.Info.Code, x.Info.Name, x.Offer.Availability, x.Offer.AddOnPrice))],
        [.. QuotaResources.All.Select(r => plan.Quota(r) is { } q
            ? new PlanQuotaDto(r, QuotaNames.Name(r), q.Limit, q.Kind, q.OveragePrice)
            : new PlanQuotaDto(r, QuotaNames.Name(r), null, QuotaKinds.Hard, null))],
        plan.GraceDays, plan.Archived);
}

/// <summary>A quota of a company and its use in the last measurement (T3, T7).</summary>
/// <param name="Used">The last measurement, <see langword="null"/> when LeaseCore has not reported it yet.</param>
/// <param name="Percent">Used of the limit.</param>
public sealed record QuotaUseDto(string Resource, string Name, long Limit, string Kind, decimal? OveragePrice, long? Used, int? Percent)
{
    internal static QuotaUseDto From(QuotaUse use) =>
        new(use.Resource, QuotaNames.Name(use.Resource), use.Limit, use.Kind, use.OveragePrice, use.Used, use.Percent);
}

/// <summary>An invoice of a company (T7, the invoices' list, the printable invoice).</summary>
/// <param name="Overdue">Unpaid after its due day.</param>
public sealed record InvoiceDto(
    string Number, string TenantId, string TenantName, DateOnly Period, IReadOnlyList<InvoiceLine> Lines, decimal Net, decimal Vat, decimal Total,
    DateOnly IssuedOn, DateOnly DueOn, InvoiceStatus Status, DateOnly? PaidOn, string? Reference, string? ClosedBy, Payer? Payer, bool Overdue)
{
    internal static InvoiceDto From(Invoice i, string tenantName, DateOnly today) => new(
        i.Number, i.TenantId, tenantName, i.Period, i.Lines, i.Net, i.Vat, i.Total, i.IssuedOn, i.DueOn, i.Status, i.PaidOn, i.Reference, i.ClosedBy,
        i.Payer, i.OverdueOn(today));
}

/// <summary>A sum waiting for the next invoice: a prorated surcharge or a correction of finance.</summary>
public sealed record ChargeDto(long Id, ChargeKind Kind, string Text, decimal Amount, DateTimeOffset At, string By)
{
    internal static ChargeDto From(Charge c) => new(c.Id, c.Kind, c.Text, c.Amount, c.At, c.By);
}

/// <summary>An invoice as it would be issued now: its month, lines and totals.</summary>
public sealed record ExpectedInvoiceDto(DateOnly Month, IReadOnlyList<InvoiceLine> Lines, decimal Net, decimal Vat, decimal Total);

/// <summary>A bought function and its monthly price.</summary>
public sealed record AddOnDto(string Feature, string Name, decimal MonthlyPrice);

/// <summary>
/// T7 «Подписка и счета»: the plan and what is bought, the period and the grace period, who pays, the next invoice as it
/// would be now, the charges that wait for it, the invoices and the quotas with their use.
/// </summary>
/// <param name="Hold">The overdue invoice that holds the company in the grace period or suspended.</param>
public sealed record SubscriptionDto(
    string TenantId, TenantStatus Status, string Plan, string PlanName, decimal PlanPrice, bool PriceFrom, IReadOnlyList<AddOnDto> AddOns,
    decimal MonthlyAmount, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly? PayingSince, DateOnly? TrialEndsOn, int GraceDays,
    int PaymentTermDays, UnpaidInvoice? Hold, Payer? Payer, ExpectedInvoiceDto? Expected, IReadOnlyList<ChargeDto> Charges,
    IReadOnlyList<InvoiceDto> Invoices, IReadOnlyList<QuotaUseDto> Quotas, DateTimeOffset? MeasuredAt);

/// <summary>W1: what the new plan costs for the rest of the month already invoiced.</summary>
/// <param name="Surcharge">BYN without VAT; it goes into the next invoice.</param>
/// <param name="From">The first day it is counted from: today.</param>
/// <param name="To">The last day of the month.</param>
/// <param name="Billed">The month is invoiced already: without it the next invoice simply has the new price.</param>
public sealed record PlanChangeDto(string Plan, decimal Surcharge, DateOnly From, DateOnly To, bool Billed);

/// <summary>A row of the list of companies (T2).</summary>
public sealed record TenantRowDto(
    string Id, string Name, TenantStatus Status, string? Reason, DateTimeOffset StatusSince, string Plan, string PlanName,
    IReadOnlyList<string> Features, decimal MonthlyAmount, DateTimeOffset CreatedAt, ProvisioningStep? Provisioning, string? ProvisioningError,
    string Cluster, string? Maintenance)
{
    internal static TenantRowDto From(Tenant t, Plan plan, TenantProvisioning? provisioning) => new(
        t.Id, t.Name, t.Status, t.Reason, t.StatusSince, plan.Code, plan.Name, t.Features, t.MonthlyAmount(plan), t.CreatedAt,
        provisioning is { Step: not ProvisioningStep.Done } ? provisioning.Step : null, provisioning?.Error, t.Cluster, t.Maintenance);
}

/// <summary>
/// A paid function of a company (T3, «Функции»): whether it has it and why. <paramref name="Source"/>: <c>plan</c>,
/// <c>addon</c> (bought), <c>grant</c> or <c>revoke</c> (exceptions), <c>none</c>.
/// </summary>
public sealed record TenantFeatureDto(string Feature, string Name, bool Enabled, string Source, Availability InPlan, decimal? MonthlyPrice, string? Reason);

/// <summary>A step of the preparation and its state: <c>done</c>, <c>running</c>, <c>failed</c> or <c>waiting</c>.</summary>
public sealed record ProvisioningStepDto(ProvisioningStep Step, string Title, string State);

/// <summary>How the company is being prepared, or was.</summary>
public sealed record ProvisioningDto(
    ProvisioningStep Step, string? Error, int Retries, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt, DateTimeOffset? FinishedAt,
    IReadOnlyList<ProvisioningStepDto> Steps)
{
    internal static ProvisioningDto From(TenantProvisioning p) => new(
        p.Step, p.Error, p.Retries, p.StartedAt, p.UpdatedAt, p.FinishedAt,
        [
            .. Enum.GetValues<ProvisioningStep>().Where(s => s != ProvisioningStep.Done).Select(s => new ProvisioningStepDto(
                s,
                TenantProvisioning.Title(s),
                s < p.Step ? "done" : s > p.Step ? "waiting" : p.Error is null ? "running" : "failed")),
        ]);
}

/// <summary>A step of the deletion of a company's data, for the card.</summary>
public sealed record DeletionStepDto(DeletionStep Step, string Title, string State);

/// <summary>How the company's data is being deleted, or was (T3, «Удаление данных»).</summary>
/// <param name="Databases">The databases dropped, with the cluster: <c>shared/leasecore_neman</c>.</param>
/// <param name="Accounts">The Keycloak accounts deleted with the organization.</param>
public sealed record DeletionDto(
    DeletionStep Step, string Why, string? Error, int Retries, IReadOnlyList<string> Databases, int Accounts, DateTimeOffset StartedAt, string StartedBy,
    DateTimeOffset UpdatedAt, DateTimeOffset? FinishedAt, IReadOnlyList<DeletionStepDto> Steps)
{
    internal static DeletionDto From(TenantDeletion d) => new(
        d.Step, d.Why, d.Error, d.Retries, d.Databases, d.Accounts, d.StartedAt, d.StartedBy, d.UpdatedAt, d.FinishedAt,
        [
            .. Enum.GetValues<DeletionStep>().Where(s => s != DeletionStep.Done).Select(s => new DeletionStepDto(
                s,
                TenantDeletion.Title(s),
                s < d.Step ? "done" : s > d.Step ? "waiting" : d.Error is null ? "running" : "failed")),
        ]);
}

/// <summary>Deletes a closed company's data now, before its keeping ends: the company's code typed again confirms it.</summary>
public sealed record DeleteTenantRequest(string Confirm);

public sealed class DeleteTenantRequestValidator : AbstractValidator<DeleteTenantRequest>
{
    public DeleteTenantRequestValidator() => RuleFor(r => r.Confirm).NotEmpty().MaximumLength(30);
}

public sealed record AdministratorDto(string Email, string LastName, string FirstName, string? MiddleName, string? PersonnelNumber);

/// <summary>The card of a company (T3–T7).</summary>
/// <param name="NextStatuses">The statuses an administrator may move it to now (W4 and the like).</param>
/// <param name="Quotas">The plan's limits and their use in the last measurement of the month.</param>
/// <param name="Hold">The overdue invoice that holds it in the grace period or suspended.</param>
/// <param name="Restore">Its last restore at a moment (T5, W7).</param>
/// <param name="Deletion">The deletion of its data, once started.</param>
/// <param name="CanDelete">The caller may delete its data now: it is closed, nothing moves or restores it, and the caller owns the platform.</param>
public sealed record TenantCardDto(
    string Id, string Name, TenantStatus Status, string? Reason, DateTimeOffset StatusSince, DateOnly? DataKeptUntil, DateOnly? TrialEndsOn,
    PlanDto Plan, decimal MonthlyAmount, IReadOnlyList<TenantFeatureDto> Features, string Host, string Cluster, string Database, string Bucket,
    AdministratorDto? Administrator, DateTimeOffset CreatedAt, string CreatedBy, IReadOnlyList<TenantStatus> NextStatuses,
    IReadOnlyList<TenantStatusChange> History, ProvisioningDto? Provisioning, IReadOnlyList<JournalEntryDto> Journal,
    IReadOnlyList<QuotaUseDto> Quotas, DateTimeOffset? MeasuredAt, UnpaidInvoice? Hold,
    string ClusterName, ClusterTier ClusterTier, string? Maintenance, MoveDto? Move, RestoreDto? Restore, IReadOnlyList<QuotaExtraDto> QuotaExtras,
    DeletionDto? Deletion, bool CanDelete);

/// <summary>An addition to a limit of the plan for one company (T3, «Квоты»).</summary>
/// <param name="Amount">Added to the plan's limit: bytes for storage and the database.</param>
/// <param name="MonthlyPrice">What it costs a month; <see langword="null"/> for an exception.</param>
public sealed record QuotaExtraDto(string Resource, string Name, long Amount, decimal? MonthlyPrice, string? Reason, DateTimeOffset Since, string By)
{
    internal static QuotaExtraDto From(QuotaExtra e) => new(e.Resource, QuotaNames.Name(e.Resource), e.Amount, e.MonthlyPrice, e.Reason, e.Since, e.By);
}

public sealed record JournalEntryDto(long Id, DateTimeOffset At, string Actor, string? TenantId, string Action, string Details)
{
    internal static JournalEntryDto From(JournalEntry e) => new(e.Id, e.At, e.Actor, e.TenantId, e.Action, e.Details);
}

public sealed record PlanCountDto(string Plan, string Name, int Tenants);

/// <summary>
/// The overview (T1): how many companies in each status and plan, the monthly revenue, the unpaid and overdue invoices
/// (with VAT), what needs attention.
/// </summary>
public sealed record OverviewDto(
    int Tenants, IReadOnlyDictionary<TenantStatus, int> ByStatus, IReadOnlyList<PlanCountDto> ByPlan, decimal MonthlyRevenue,
    IReadOnlyList<TenantRowDto> Attention, IReadOnlyList<JournalEntryDto> Recent, decimal Unpaid, int OverdueInvoices, decimal Overdue);

/// <summary>A paid function in words and what each plan offers of it (F1).</summary>
public sealed record FeatureDto(string Code, string Name, string Description, IReadOnlyDictionary<string, Availability> Plans, int Tenants);

/// <summary>The administrator of the platform.</summary>
public sealed record PlatformUserDto(string? Subject, string? UserName, string? Name, string? Email, IReadOnlyList<string> Roles);

/// <summary>A new company (T9): its code is its address and never changes; the first administrator is invited by e-mail.</summary>
public sealed record CreateTenantRequest(string Id, string Name, string Plan, AdministratorDto Administrator);

public sealed class CreateTenantRequestValidator : AbstractValidator<CreateTenantRequest>
{
    public CreateTenantRequestValidator()
    {
        RuleFor(r => r.Id).Must(TenantCatalog.IsCode)
            .WithMessage("Код: латинские строчные буквы, цифры и дефис, от 2 до 30 знаков, первая буква.");
        RuleFor(r => r.Id).Must(id => !Reserved.Contains(id)).WithMessage("Этот код занят служебным адресом.");
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Plan).NotEmpty();
        RuleFor(r => r.Administrator).NotNull();
        RuleFor(r => r.Administrator.Email).NotEmpty().EmailAddress().MaximumLength(200).When(r => r.Administrator is not null);
        RuleFor(r => r.Administrator.LastName).NotEmpty().MaximumLength(100).When(r => r.Administrator is not null);
        RuleFor(r => r.Administrator.FirstName).NotEmpty().MaximumLength(100).When(r => r.Administrator is not null);
        RuleFor(r => r.Administrator.MiddleName).MaximumLength(100).When(r => r.Administrator is not null);
        RuleFor(r => r.Administrator.PersonnelNumber).MaximumLength(20).When(r => r.Administrator is not null);
    }

    /// <summary>Hosts of the platform itself.</summary>
    private static readonly HashSet<string> Reserved = ["www", "api", "app", "admin", "platform", "auth", "keycloak", "mail", "status", "system"];
}

public sealed record RenameTenantRequest(string Name);

public sealed class RenameTenantRequestValidator : AbstractValidator<RenameTenantRequest>
{
    public RenameTenantRequestValidator() => RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
}

/// <summary>W4 and the like: the status and, for a suspended or closed company, the reason its staff will read.</summary>
public sealed record ChangeStatusRequest(TenantStatus Status, string? Reason);

public sealed class ChangeStatusRequestValidator : AbstractValidator<ChangeStatusRequest>
{
    public ChangeStatusRequestValidator()
    {
        RuleFor(r => r.Status).IsInEnum();
        RuleFor(r => r.Reason).MaximumLength(500);
    }
}

/// <summary>W1.</summary>
public sealed record ChangePlanRequest(string Plan);

/// <summary>W8: buy a function on top of the plan, or give or take one away by exception (with a reason).</summary>
public sealed record AddFeatureRequest(string Feature, ExtraKind Kind, string? Reason);

public sealed class AddFeatureRequestValidator : AbstractValidator<AddFeatureRequest>
{
    public AddFeatureRequestValidator()
    {
        RuleFor(r => r.Feature).NotEmpty();
        RuleFor(r => r.Kind).IsInEnum();
        RuleFor(r => r.Reason).MaximumLength(500);
    }
}

public sealed record PlanOfferRequest(string Feature, Availability Availability, decimal? AddOnPrice);

/// <summary>A limit of B2; <see langword="null"/> <paramref name="Limit"/> takes it away.</summary>
public sealed record PlanQuotaRequest(string Resource, long? Limit, string Kind, decimal? OveragePrice);

/// <summary>B2: the plan's name, price, offer of every function it names, its limits and its grace period.</summary>
public sealed record UpdatePlanRequest(
    string Name, decimal MonthlyPrice, bool PriceFrom, IReadOnlyList<PlanOfferRequest> Features, IReadOnlyList<PlanQuotaRequest>? Quotas = null,
    int? GraceDays = null);

public sealed class UpdatePlanRequestValidator : AbstractValidator<UpdatePlanRequest>
{
    public UpdatePlanRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.MonthlyPrice).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, ignoreTrailingZeros: true);
        RuleForEach(r => r.Features).ChildRules(f =>
        {
            f.RuleFor(x => x.Availability).IsInEnum();
            f.RuleFor(x => x.AddOnPrice).GreaterThan(0).When(x => x.Availability == Availability.AddOn)
                .WithMessage("У докупаемой функции должна быть цена.");
        });
        RuleForEach(r => r.Quotas).ChildRules(q =>
        {
            q.RuleFor(x => x.Resource).Must(QuotaResources.All.Contains).WithMessage("Такой квоты нет.");
            q.RuleFor(x => x.Limit).GreaterThanOrEqualTo(0);
            q.RuleFor(x => x.Kind).Must(QuotaKinds.All.Contains).WithMessage("Такого вида превышения нет.");
            q.RuleFor(x => x.OveragePrice).GreaterThan(0).When(x => x.Kind == QuotaKinds.Overage && x.Limit is not null)
                .WithMessage("У квоты с перерасходом должна быть цена перерасхода.");
        });
        RuleFor(r => r.GraceDays).InclusiveBetween(0, 90);
    }
}

/// <summary>B3: a new plan, empty or a copy of <paramref name="CopyOf"/>; it is edited in B2 after.</summary>
public sealed record CreatePlanRequest(string Code, string Name, decimal MonthlyPrice, bool PriceFrom, string? CopyOf);

public sealed partial class CreatePlanRequestValidator : AbstractValidator<CreatePlanRequest>
{
    public CreatePlanRequestValidator()
    {
        RuleFor(r => r.Code).Matches(Code()).WithMessage("Код: латинские строчные буквы, цифры и дефис, от 2 до 30 знаков, первая буква.");
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.MonthlyPrice).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, ignoreTrailingZeros: true);
        RuleFor(r => r.CopyOf).MaximumLength(30);
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z][a-z0-9-]{1,29}$")]
    private static partial System.Text.RegularExpressions.Regex Code();
}

/// <summary>T3: <paramref name="Amount"/> on top of the plan's limit (bytes for storage and the database), bought or by exception.</summary>
public sealed record QuotaExtraRequest(long Amount, decimal? MonthlyPrice, string? Reason);

public sealed class QuotaExtraRequestValidator : AbstractValidator<QuotaExtraRequest>
{
    public QuotaExtraRequestValidator()
    {
        RuleFor(r => r.Amount).GreaterThan(0);
        RuleFor(r => r.MonthlyPrice).GreaterThanOrEqualTo(0).PrecisionScale(12, 2, ignoreTrailingZeros: true).When(r => r.MonthlyPrice is not null);
        RuleFor(r => r.Reason).NotEmpty().When(r => r.MonthlyPrice is not > 0).WithMessage("Бесплатная добавка к лимиту это исключение: нужна причина.");
        RuleFor(r => r.Reason).MaximumLength(500);
    }
}

/// <summary>T7: who pays the company's invoices; they go into the invoices issued from now on.</summary>
public sealed record PayerRequest(string Name, string? Unp, string? Address, string? Account, string? Email);

public sealed class PayerRequestValidator : AbstractValidator<PayerRequest>
{
    public PayerRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Unp).Matches("^[0-9]{9}$").When(r => !string.IsNullOrEmpty(r.Unp)).WithMessage("УНП: 9 цифр.");
        RuleFor(r => r.Address).MaximumLength(300);
        RuleFor(r => r.Account).MaximumLength(40);
        RuleFor(r => r.Email).EmailAddress().MaximumLength(200).When(r => !string.IsNullOrEmpty(r.Email));
    }
}

/// <summary>T7, «Разовые корректировки»: a discount (negative) or a charge into the next invoice, with a reason for the journal.</summary>
public sealed record ChargeRequest(string Text, decimal Amount);

public sealed class ChargeRequestValidator : AbstractValidator<ChargeRequest>
{
    public ChargeRequestValidator()
    {
        RuleFor(r => r.Text).NotEmpty().MaximumLength(300);
        RuleFor(r => r.Amount).NotEqual(0).PrecisionScale(12, 2, ignoreTrailingZeros: true);
    }
}

/// <summary>The money came: the day and the payment order.</summary>
public sealed record PaymentRequest(DateOnly PaidOn, string? Reference);

public sealed class PaymentRequestValidator : AbstractValidator<PaymentRequest>
{
    public PaymentRequestValidator() => RuleFor(r => r.Reference).MaximumLength(500);
}

/// <summary>Why the invoice is cancelled.</summary>
public sealed record CancelInvoiceRequest(string Reason);

public sealed class CancelInvoiceRequestValidator : AbstractValidator<CancelInvoiceRequest>
{
    public CancelInvoiceRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(500);
}
