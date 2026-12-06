using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Domain;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Contracts.Revisions;

/// <summary>A field of a revision as a person reads it.</summary>
/// <param name="Path">Stable key, e.g. <c>items[0].color</c>.</param>
/// <param name="Sensitive">ORG-9: shown masked without <c>pii.read</c>.</param>
public sealed record RevisionField(string Path, FieldGroup Group, string Label, string? Value, bool Sensitive = false);

/// <summary>CTR-6: one changed field between two states of a revision; <c>null</c> is «not set».</summary>
public sealed record FieldChange(string Path, FieldGroup Group, string Label, string? Old, string? New, bool Sensitive = false)
{
    /// <summary>ORG-9: without <c>pii.read</c> a sensitive change shows that it changed, not the values.</summary>
    public FieldChange For(bool canReadSensitive) =>
        !Sensitive || canReadSensitive ? this : this with { Old = Old is null ? null : Mask.Hidden, New = New is null ? null : Mask.Hidden };
}

/// <summary>
/// CTR-6: the JSON diff of two states of a revision with human field names. A state is flattened into fields with
/// Russian labels (<see cref="Flatten"/>), the fields are compared by path. CTR-3 uses the same fields to check that a
/// supplementary agreement changes only what its kind allows. Pure: no I/O.
/// </summary>
public static class RevisionDiff
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly Dictionary<string, string> AddressKinds = new(StringComparer.Ordinal)
    {
        ["Legal"] = "юридический",
        ["Actual"] = "фактический",
        ["Residence"] = "регистрации",
    };

    public static IReadOnlyList<RevisionField> Flatten(DraftPayload state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var fields = new List<RevisionField>
        {
            new("signedOn", FieldGroup.Revision, "Дата подписания", Date(state.SignedOn)),
            new("effectiveFrom", FieldGroup.Revision, "Действует с", Date(state.EffectiveFrom)),
            new("basis", FieldGroup.Revision, "Основание", string.IsNullOrWhiteSpace(state.Basis) ? null : state.Basis.Trim()),
        };

        var snapshot = state.Snapshot;
        var terms = snapshot.Terms;
        fields.Add(new("terms.termMonths", FieldGroup.Terms, "Срок, мес.", Number(terms.TermMonths)));
        fields.Add(new("terms.scheduleType", FieldGroup.Terms, "Тип графика", ScheduleTypeName(terms.ScheduleType)));
        fields.Add(new("terms.paymentDay", FieldGroup.Terms, "День платежа", Number(terms.PaymentDay)));
        fields.Add(new("terms.buyoutPercent", FieldGroup.Terms, "Выкупная стоимость, %", Number(terms.BuyoutPercent)));
        fields.Add(new(
            "terms.seasonalCoefficients",
            FieldGroup.Terms,
            "Сезонные коэффициенты",
            terms.ScheduleType == ScheduleType.Seasonal && terms.SeasonalCoefficients is { } coefficients ? string.Join("; ", coefficients.Select(Number)) : null));
        fields.Add(new(
            "terms.manualPrincipal",
            FieldGroup.Terms,
            "Индивидуальный график, возмещение",
            terms.ManualPrincipal is { Count: > 0 } manual ? string.Join("; ", manual.Select(m => $"№ {m.Number}: {Number(m.Principal)}")) : null));

        foreach (var item in snapshot.Items)
        {
            var name = ItemName(item, snapshot.Items.Count);
            fields.Add(new($"items[{item.Index}].rate", FieldGroup.Terms, $"{name} · Ставка, % годовых", item.Rate.Value is { } rate ? Number(rate) : null));
            foreach (var characteristic in item.Characteristics)
            {
                var value = characteristic.Display ?? Show(characteristic.Value);
                fields.Add(new(
                    $"items[{item.Index}].{characteristic.Code}",
                    FieldGroup.Items,
                    $"{name} · {characteristic.Name}",
                    value is null ? null : characteristic.Unit is null ? value : $"{value} {characteristic.Unit}",
                    characteristic.Sensitive));
            }
        }

        foreach (var role in snapshot.Participants.GroupBy(p => p.Role, StringComparer.Ordinal))
        {
            fields.Add(new(
                $"participants.{role.Key}", FieldGroup.Participants, role.First().RoleName, string.Join("; ", role.Select(p => p.Card.Party.DisplayName))));
        }

        fields.AddRange(Details(snapshot.Client));
        return fields;
    }

    /// <summary>The fields that differ, in the order of <paramref name="to"/>, then the ones only <paramref name="from"/> has.</summary>
    public static IReadOnlyList<FieldChange> Compare(IReadOnlyList<RevisionField> from, IReadOnlyList<RevisionField> to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var old = from.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var paths = to.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var changes = new List<FieldChange>();
        foreach (var field in to)
        {
            var before = old.GetValueOrDefault(field.Path);
            if (!string.Equals(before?.Value, field.Value, StringComparison.Ordinal))
            {
                changes.Add(new(field.Path, field.Group, field.Label, before?.Value, field.Value, field.Sensitive || before?.Sensitive == true));
            }
        }

        changes.AddRange(from
            .Where(f => !paths.Contains(f.Path) && f.Value is not null)
            .Select(f => new FieldChange(f.Path, f.Group, f.Label, f.Value, null, f.Sensitive)));
        return changes;
    }

    public static IReadOnlyList<FieldChange> Compare(DraftPayload from, DraftPayload to) => Compare(Flatten(from), Flatten(to));

    public static string ItemName(ItemSnapshot item, int count)
    {
        ArgumentNullException.ThrowIfNull(item);
        return count > 1 ? $"{item.AssetTypeName} {item.Index + 1}" : item.AssetTypeName;
    }

    public static string ScheduleTypeName(ScheduleType type) => type switch
    {
        ScheduleType.Annuity => "аннуитетный",
        ScheduleType.Differentiated => "дифференцированный",
        ScheduleType.Seasonal => "сезонный",
        _ => type.ToString(),
    };

    /// <summary>The client's details (реквизиты): what a «смена реквизитов» changes.</summary>
    private static IEnumerable<RevisionField> Details(PartyCard card)
    {
        const string Client = "Лизингополучатель";
        var party = card.Party;
        yield return new("client.name", FieldGroup.Details, $"{Client} · Наименование", party.DisplayName);
        yield return new("client.unp", FieldGroup.Details, $"{Client} · УНП", party.Unp);
        if (party.Organization is { } organization)
        {
            yield return new("client.legalForm", FieldGroup.Details, $"{Client} · Организационно-правовая форма", card.LegalFormName ?? organization.LegalForm);
            yield return new("client.head", FieldGroup.Details, $"{Client} · Руководитель", organization.HeadName);
        }

        if (party.Person is { DocumentNumber: not null } person)
        {
            yield return new(
                "client.document", FieldGroup.Details, $"{Client} · Документ", $"{card.DocumentTypeName ?? person.DocumentType} {person.DocumentNumber}", Sensitive: true);
        }

        foreach (var address in party.Addresses)
        {
            yield return new(
                $"client.address.{address.Kind}",
                FieldGroup.Details,
                $"{Client} · Адрес ({AddressKinds.GetValueOrDefault(address.Kind, address.Kind)})",
                string.Join(", ", new[] { address.PostalCode, address.City, address.Line }.Where(s => !string.IsNullOrWhiteSpace(s))),
                address.IsResidence);
        }

        yield return new(
            "client.accounts",
            FieldGroup.Details,
            $"{Client} · Счета",
            party.BankAccounts.Count == 0 ? null : string.Join("; ", party.BankAccounts.Select(a => $"{a.Iban} ({a.CurrencyCode}, БИК {a.BankBic})")),
            Sensitive: true);
        yield return new(
            "client.contacts",
            FieldGroup.Details,
            $"{Client} · Контакты",
            party.Contacts.Count == 0 ? null : string.Join("; ", party.Contacts.Select(c => c.Value)),
            Sensitive: true);
    }

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString("#,0.##", Ru);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? Show(JsonNode? value) => value switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.True => "да",
        JsonValue v when v.GetValueKind() == JsonValueKind.False => "нет",
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => Number(decimal.Parse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture)),
        JsonArray a => string.Join(", ", a.Select(Show)),
        JsonObject { Count: 2 } money when money["amount"] is { } amount && money["currency"] is { } currency => $"{Show(amount)} {Show(currency)}",
        _ => value.ToJsonString(),
    };
}
