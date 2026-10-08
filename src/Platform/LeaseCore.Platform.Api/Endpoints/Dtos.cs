using FluentValidation;
using TenantCatalog = LeaseCore.Infrastructure.Tenancy.TenantCatalog;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Provisioning;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>What a plan offers of a function.</summary>
public sealed record PlanFeatureDto(string Feature, string Name, Availability Availability, decimal? AddOnPrice);

/// <summary>A plan (B1, B2): its price, its offer of every paid function and how many companies are on it.</summary>
public sealed record PlanDto(string Code, string Name, decimal MonthlyPrice, bool PriceFrom, bool Trial, int Tenants, IReadOnlyList<PlanFeatureDto> Features)
{
    internal static PlanDto From(Plan plan, int tenants) => new(
        plan.Code, plan.Name, plan.MonthlyPrice, plan.PriceFrom, plan.Trial, tenants,
        [.. FeatureCatalog.All.Select(f => (Info: f, Offer: plan.Offer(f.Code))).Select(x => new PlanFeatureDto(x.Info.Code, x.Info.Name, x.Offer.Availability, x.Offer.AddOnPrice))]);
}

/// <summary>A row of the list of companies (T2).</summary>
public sealed record TenantRowDto(
    string Id, string Name, TenantStatus Status, string? Reason, DateTimeOffset StatusSince, string Plan, string PlanName,
    IReadOnlyList<string> Features, decimal MonthlyAmount, DateTimeOffset CreatedAt, ProvisioningStep? Provisioning, string? ProvisioningError)
{
    internal static TenantRowDto From(Tenant t, Plan plan, TenantProvisioning? provisioning) => new(
        t.Id, t.Name, t.Status, t.Reason, t.StatusSince, plan.Code, plan.Name, t.Features, t.MonthlyAmount(plan), t.CreatedAt,
        provisioning is { Step: not ProvisioningStep.Done } ? provisioning.Step : null, provisioning?.Error);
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

public sealed record AdministratorDto(string Email, string LastName, string FirstName, string? MiddleName, string? PersonnelNumber);

/// <summary>The card of a company (T3–T7).</summary>
/// <param name="NextStatuses">The statuses an administrator may move it to now (W4 and the like).</param>
public sealed record TenantCardDto(
    string Id, string Name, TenantStatus Status, string? Reason, DateTimeOffset StatusSince, DateOnly? DataKeptUntil, DateOnly? TrialEndsOn,
    PlanDto Plan, decimal MonthlyAmount, IReadOnlyList<TenantFeatureDto> Features, string Host, string Cluster, string Database, string Bucket,
    AdministratorDto? Administrator, DateTimeOffset CreatedAt, string CreatedBy, IReadOnlyList<TenantStatus> NextStatuses,
    IReadOnlyList<TenantStatusChange> History, ProvisioningDto? Provisioning, IReadOnlyList<JournalEntryDto> Journal);

public sealed record JournalEntryDto(long Id, DateTimeOffset At, string Actor, string? TenantId, string Action, string Details)
{
    internal static JournalEntryDto From(JournalEntry e) => new(e.Id, e.At, e.Actor, e.TenantId, e.Action, e.Details);
}

public sealed record PlanCountDto(string Plan, string Name, int Tenants);

/// <summary>The overview (T1): how many companies in each status and plan, the monthly revenue, what needs attention.</summary>
public sealed record OverviewDto(
    int Tenants, IReadOnlyDictionary<TenantStatus, int> ByStatus, IReadOnlyList<PlanCountDto> ByPlan, decimal MonthlyRevenue,
    IReadOnlyList<TenantRowDto> Attention, IReadOnlyList<JournalEntryDto> Recent);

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

/// <summary>B2: the plan's name, price and offer of every function it names.</summary>
public sealed record UpdatePlanRequest(string Name, decimal MonthlyPrice, bool PriceFrom, IReadOnlyList<PlanOfferRequest> Features);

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
    }
}
