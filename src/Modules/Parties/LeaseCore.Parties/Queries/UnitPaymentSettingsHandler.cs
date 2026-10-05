using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Payments;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Parties.Queries;

/// <summary>ORG-16: the payment settings of a unit, own or inherited from the nearest ancestor.</summary>
[NonTransactional]
public static class UnitPaymentSettingsHandler
{
    public static async Task<UnitPaymentSettingsResult> Handle(GetUnitPaymentSettings query, PartiesDbContext db, CancellationToken ct)
    {
        var effective = await EffectiveAsync(db, query.UnitPath, ct);
        return effective is { } found
            ? new UnitPaymentSettingsResult(found.Unit.Id, found.Unit.Name, found.Settings.Recipient, found.Settings.RecipientUnp, found.Settings.PurposeTemplate, found.Settings.Methods)
            : new UnitPaymentSettingsResult(null, null, null, null, PaymentPurpose.Default, []);
    }

    /// <summary>The settings in force at <paramref name="path"/> and the unit they belong to; <c>null</c> when there are none.</summary>
    internal static async Task<(OrgUnit Unit, UnitPaymentSettings Settings)?> EffectiveAsync(PartiesDbContext db, string path, CancellationToken ct)
    {
        // A tree has a handful of configured units: every one is read and the nearest ancestor picked in memory.
        var configured = await db.UnitPaymentSettings.AsNoTracking()
            .Join(db.OrgUnits.AsNoTracking(), s => s.UnitId, u => u.Id, (s, u) => new { Settings = s, Unit = u })
            .ToListAsync(ct);
        var source = UnitPaymentInheritance.Source(path, configured.Select(c => c.Unit.Path.ToString()));
        return configured.SingleOrDefault(c => c.Unit.Path.ToString() == source) is { } found ? (found.Unit, found.Settings) : null;
    }
}
