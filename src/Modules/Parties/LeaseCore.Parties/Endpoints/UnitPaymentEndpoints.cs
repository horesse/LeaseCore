using FluentValidation;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.Parties.Queries;
using LeaseCore.SharedKernel.Payments;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

/// <param name="Own">The unit has its own settings; otherwise they come from <paramref name="SourceUnitId"/>.</param>
/// <param name="SourceUnitId">The unit whose settings apply; <c>null</c> when no unit up to the root has any.</param>
public sealed record UnitPaymentDto(
    long UnitId,
    bool Own,
    long? SourceUnitId,
    string? SourceUnitName,
    string? Recipient,
    string? RecipientUnp,
    string PurposeTemplate,
    IReadOnlyList<PaymentMethod> Methods);

public sealed record SaveUnitPaymentRequest(string Recipient, string RecipientUnp, string PurposeTemplate, IReadOnlyList<PaymentMethod> Methods);

public sealed class SaveUnitPaymentRequestValidator : AbstractValidator<SaveUnitPaymentRequest>
{
    public SaveUnitPaymentRequestValidator()
    {
        RuleFor(r => r.Methods).NotNull();
        RuleForEach(r => r.Methods).NotNull().ChildRules(m => m.RuleFor(x => x.ContractCurrencies).NotNull());
    }
}

/// <summary>
/// ORG-16: the «Оплата» of a unit. Every employee reads it (the contract card shows how to pay); the reference data
/// administrator sets own methods or returns the unit to those of its ancestor.
/// </summary>
[Tags("Org units")]
public static class UnitPaymentEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/org-units/{id:long}/payment")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<UnitPaymentDto>, NotFound>> Get(
        long id, PartiesDbContext db, CancellationToken ct)
    {
        var unit = await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        return unit is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(db, unit, ct));
    }

    [WolverinePut("/api/org-units/{id:long}/payment")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<Results<Ok<UnitPaymentDto>, NotFound>> Save(
        long id, SaveUnitPaymentRequest request, PartiesDbContext db, ILogger<UnitPaymentSettings> logger, CancellationToken ct)
    {
        var unit = await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (unit is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.UnitPaymentSettings.FindAsync([id], ct) is { } settings)
        {
            settings.Change(request.Recipient, request.RecipientUnp, request.PurposeTemplate, request.Methods);
        }
        else
        {
            settings = UnitPaymentSettings.Create(id, request.Recipient, request.RecipientUnp, request.PurposeTemplate, request.Methods);
            db.UnitPaymentSettings.Add(settings);
        }

        await db.SaveChangesAsync(ct);
        PartiesLog.UnitPaymentChanged(logger, id, settings.Methods.Count);
        return TypedResults.Ok(await ToDtoAsync(db, unit, ct));
    }

    // «Как у вышестоящего»: the own settings go, the ancestor's apply from now on.
    [WolverineDelete("/api/org-units/{id:long}/payment")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<Results<Ok<UnitPaymentDto>, NotFound>> Reset(
        long id, PartiesDbContext db, ILogger<UnitPaymentSettings> logger, CancellationToken ct)
    {
        var unit = await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (unit is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.UnitPaymentSettings.FindAsync([id], ct) is { } settings)
        {
            db.UnitPaymentSettings.Remove(settings);
            await db.SaveChangesAsync(ct);
            PartiesLog.UnitPaymentChanged(logger, id, 0);
        }

        return TypedResults.Ok(await ToDtoAsync(db, unit, ct));
    }

    private static async Task<UnitPaymentDto> ToDtoAsync(PartiesDbContext db, OrgUnit unit, CancellationToken ct)
    {
        var effective = await UnitPaymentSettingsHandler.EffectiveAsync(db, unit.Path.ToString(), ct);
        return effective is var (source, settings)
            ? new UnitPaymentDto(unit.Id, source.Id == unit.Id, source.Id, source.Name, settings.Recipient, settings.RecipientUnp, settings.PurposeTemplate, settings.Methods)
            : new UnitPaymentDto(unit.Id, false, null, null, null, null, PaymentPurpose.Default, []);
    }
}
