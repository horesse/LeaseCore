using LeaseCore.Contracts.Domain;

namespace LeaseCore.Contracts.Revisions;

/// <summary>CTR-3: groups of revision fields; a kind of supplementary agreement may change only its own groups.</summary>
public enum FieldGroup
{
    /// <summary>Dates and ground of the revision: every kind sets them.</summary>
    Revision = 1,

    /// <summary>Term, schedule type, payment day, buyout, seasonal coefficients, rates.</summary>
    Terms,

    /// <summary>The characteristics of the items.</summary>
    Items,

    /// <summary>Guarantors, co-lessees, agents.</summary>
    Participants,

    /// <summary>The client's details: name, UNP, addresses, accounts, contacts.</summary>
    Details,
}

/// <summary>CTR-3: what each kind of supplementary agreement is called, what it may change and how it treats the schedule.</summary>
public static class RevisionKinds
{
    public static IReadOnlyList<RevisionKind> Supplementary { get; } =
    [
        RevisionKind.Restructuring,
        RevisionKind.Details,
        RevisionKind.ItemReplacement,
        RevisionKind.Participants,
        RevisionKind.EarlyBuyout,
        RevisionKind.Termination,
    ];

    public static string Name(RevisionKind kind) => kind switch
    {
        RevisionKind.Initial => "Договор",
        RevisionKind.Restructuring => "Изменение графика",
        RevisionKind.Details => "Смена реквизитов",
        RevisionKind.ItemReplacement => "Замена предмета",
        RevisionKind.Participants => "Изменение участников",
        RevisionKind.EarlyBuyout => "Досрочный выкуп",
        RevisionKind.Termination => "Расторжение",
        RevisionKind.RateChange => "Изменение ставки по индексу",
        _ => kind.ToString(),
    };

    /// <summary>The groups the kind may change besides <see cref="FieldGroup.Revision"/>.</summary>
    public static IReadOnlySet<FieldGroup> Editable(RevisionKind kind) => kind switch
    {
        RevisionKind.Restructuring => new HashSet<FieldGroup> { FieldGroup.Terms },
        RevisionKind.Details => new HashSet<FieldGroup> { FieldGroup.Details },
        RevisionKind.ItemReplacement => new HashSet<FieldGroup> { FieldGroup.Items },
        RevisionKind.Participants => new HashSet<FieldGroup> { FieldGroup.Participants },
        _ => new HashSet<FieldGroup>(),
    };

    /// <summary>The kinds that are pointless without a change in their groups: signing them unchanged is refused.</summary>
    public static bool RequiresChange(RevisionKind kind) => Editable(kind).Count > 0;
}
