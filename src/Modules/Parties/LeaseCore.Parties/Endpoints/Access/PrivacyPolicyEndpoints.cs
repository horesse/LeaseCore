using FluentValidation;
using LeaseCore.Infrastructure.Hosting;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints.Access;

public sealed record PrivacyPolicySettings(
    int Revision, PrivacyPolicyContent Draft, string? PublishedEdition, DateTimeOffset? PublishedAt, bool HasUnpublishedChanges);

public sealed record SavePrivacyPolicyDraft(int Revision, PrivacyPolicyContent Draft);

public sealed record PublishPrivacyPolicy(int Revision);

public sealed class SavePrivacyPolicyDraftValidator : AbstractValidator<SavePrivacyPolicyDraft>
{
    public SavePrivacyPolicyDraftValidator()
    {
        RuleFor(r => r.Draft).NotNull().ChildRules(draft =>
        {
            draft.RuleFor(p => p.Edition).NotNull().MaximumLength(40);
            draft.RuleFor(p => p.OperatorName).NotNull().MaximumLength(300);
            draft.RuleFor(p => p.OperatorAddress).NotNull().MaximumLength(600);
            draft.RuleFor(p => p.OperatorContact).NotNull().MaximumLength(600);
            draft.RuleFor(p => p.LegalBases).NotNull().MaximumLength(4000);
            draft.RuleFor(p => p.Retention).NotNull().MaximumLength(4000);
            draft.RuleFor(p => p.Recipients).NotNull().MaximumLength(4000);
            draft.RuleFor(p => p.Transfers).NotNull().MaximumLength(4000);
        });
    }
}

[Tags("Access")]
public static class PrivacyPolicyEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access/privacy-policy")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyPolicySettings> Get(PartiesDbContext db, CancellationToken ct) =>
        ToSettings(await db.PrivacyPolicy.AsNoTracking().SingleAsync(ct));

    [WolverinePut("/api/access/privacy-policy")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyPolicySettings> Save(SavePrivacyPolicyDraft request, PartiesDbContext db, CancellationToken ct)
    {
        var policy = await db.PrivacyPolicy.SingleAsync(ct);
        policy.SaveDraft(request.Revision, request.Draft);
        await db.SaveChangesAsync(ct);
        return ToSettings(policy);
    }

    [WolverinePost("/api/access/privacy-policy/publish")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<PrivacyPolicySettings> Publish(
        PublishPrivacyPolicy request, PartiesDbContext db, TimeProvider clock, IConfiguration configuration, CancellationToken ct)
    {
        var policy = await db.PrivacyPolicy.SingleAsync(ct);
        var productionDate = DeploymentProfile.IsDemo(configuration) ? (DateOnly?)null : DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        policy.Publish(request.Revision, clock.GetUtcNow(), productionDate);
        await db.SaveChangesAsync(ct);
        return ToSettings(policy);
    }

    private static PrivacyPolicySettings ToSettings(PrivacyPolicyConfiguration policy) => new(
        policy.Revision, policy.Draft ?? PrivacyPolicyContent.Empty, policy.Published?.Edition, policy.PublishedAt, policy.Draft != policy.Published);
}
