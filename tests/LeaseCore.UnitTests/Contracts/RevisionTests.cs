using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using static LeaseCore.UnitTests.Contracts.ContractFixtures;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>CTR-3–6: kinds of supplementary agreement, dates of a revision, the contract on a date, the diff.</summary>
public sealed class RevisionTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 25, 12, 0, 0, TimeSpan.FromHours(3));
    private static readonly Actor Manager = new("m1", "Менеджер");

    private static (Contract Contract, Revision Initial) Concluded()
    {
        var inputs = Inputs();
        var schedule = Schedule(inputs);
        var snapshot = SnapshotBuilder.Build(inputs, schedule, SignedOn);
        var contract = Contract.Conclude("AGRO-2026-000001", snapshot, SignedOn, 7, new LTree("hq.minsk.minsk1"), [], Manager, Now);
        return (contract, Revision.Initial(contract, snapshot, schedule, SignedOn, Manager, Now));
    }

    private static Revision Supplementary(Contract contract, Revision @base, RevisionKind kind, int number, DateOnly signedOn, DateOnly effectiveFrom, DateTimeOffset at, string? basis = null)
    {
        var draft = RevisionDraft.Open(contract, @base, kind, number, Manager, at);
        return Revision.Supplementary(draft, RevisionDrafting.PayloadOf(@base) with { SignedOn = signedOn, EffectiveFrom = effectiveFrom, Basis = basis }, Manager, at);
    }

    [Fact]
    public void E6_contract_on_the_15th_differs_from_what_we_knew_on_the_15th()
    {
        var (contract, initial) = Concluded();
        var signedOn20th = new DateTimeOffset(2026, 10, 20, 15, 0, 0, TimeSpan.FromHours(3));
        var restructuring = Supplementary(contract, initial, RevisionKind.Restructuring, 2, new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 1), signedOn20th);
        var revisions = new[] { initial, restructuring };
        var on15th = new DateOnly(2026, 10, 15);
        var endOf15th = new DateTimeOffset(2026, 10, 16, 0, 0, 0, TimeSpan.FromHours(3));

        Assert.Same(restructuring, RevisionTimeline.InForce(revisions, on15th));
        Assert.Same(initial, RevisionTimeline.InForce(revisions, on15th, endOf15th));
        Assert.Same(initial, RevisionTimeline.InForce(revisions, new DateOnly(2026, 9, 30)));
        Assert.Null(RevisionTimeline.InForce(revisions, SignedOn.AddDays(-1)));
    }

    [Fact]
    public void On_the_same_effective_date_the_later_signed_revision_wins()
    {
        var (contract, initial) = Concluded();
        var effective = new DateOnly(2026, 11, 1);
        var first = Supplementary(contract, initial, RevisionKind.Details, 2, new DateOnly(2026, 10, 5), effective, Now.AddDays(10));
        var second = Supplementary(contract, first, RevisionKind.Participants, 3, new DateOnly(2026, 10, 6), effective, Now.AddDays(11));

        Assert.Same(second, RevisionTimeline.InForce([initial, second, first], effective));
        Assert.Same(second, RevisionTimeline.Latest([initial, second, first]));
    }

    [Fact]
    public void A_revision_effective_in_the_future_is_not_the_current_one_yet()
    {
        var (contract, initial) = Concluded();
        var future = Supplementary(contract, initial, RevisionKind.Details, 2, new DateOnly(2026, 9, 26), new DateOnly(2026, 12, 1), Now.AddDays(1));

        Assert.Same(initial, RevisionTimeline.Current([initial, future], new DateOnly(2026, 9, 26)));
        Assert.Same(future, RevisionTimeline.Latest([initial, future]));
    }

    [Fact]
    public void Diff_names_the_fields_in_russian_and_shows_both_values()
    {
        var (_, initial) = Concluded();
        var before = RevisionDrafting.PayloadOf(initial);
        var after = before with
        {
            EffectiveFrom = new DateOnly(2026, 10, 1),
            Snapshot = before.Snapshot with { Terms = before.Snapshot.Terms with { TermMonths = 48, ScheduleType = ScheduleType.Differentiated } },
        };

        var changes = RevisionDiff.Compare(before, after);

        Assert.Equal(["effectiveFrom", "terms.termMonths", "terms.scheduleType"], changes.Select(c => c.Path));
        var term = changes.Single(c => c.Path == "terms.termMonths");
        Assert.Equal(("Срок, мес.", "36", "48", FieldGroup.Terms), (term.Label, term.Old, term.New, term.Group));
        Assert.Equal(("аннуитетный", "дифференцированный"), (changes[2].Old, changes[2].New));
    }

    [Fact]
    public void Diff_of_a_sensitive_field_is_masked_without_pii_read()
    {
        var change = new FieldChange("client.accounts", FieldGroup.Details, "Лизингополучатель · Счета", "BY20", "BY21", Sensitive: true);

        Assert.Equal(("***", "***"), (change.For(canReadSensitive: false).Old, change.For(canReadSensitive: false).New));
        Assert.Equal("BY21", change.For(canReadSensitive: true).New);
    }

    [Fact]
    public void Each_kind_changes_only_its_own_group()
    {
        Assert.Equal([FieldGroup.Terms], RevisionKinds.Editable(RevisionKind.Restructuring));
        Assert.Equal([FieldGroup.Details], RevisionKinds.Editable(RevisionKind.Details));
        Assert.Equal([FieldGroup.Items], RevisionKinds.Editable(RevisionKind.ItemReplacement));
        Assert.Equal([FieldGroup.Participants], RevisionKinds.Editable(RevisionKind.Participants));
        Assert.Empty(RevisionKinds.Editable(RevisionKind.EarlyBuyout));
        Assert.Empty(RevisionKinds.Editable(RevisionKind.Termination));
        Assert.Equal(6, RevisionKinds.Supplementary.Count);
    }

    [Fact]
    public void Dates_may_not_be_in_the_future_or_before_the_previous_revision()
    {
        var (contract, initial) = Concluded();
        var draft = RevisionDraft.Open(contract, initial, RevisionKind.Restructuring, 2, Manager, Now);
        var today = new DateOnly(2026, 10, 20);

        var errors = RevisionDrafting.DateErrors(draft, contract, initial, RevisionDrafting.PayloadOf(initial) with { SignedOn = today.AddDays(1), EffectiveFrom = SignedOn.AddDays(-1) }, today);

        Assert.Equal(["signedOn", "effectiveFrom"], errors.Keys);
        Assert.Empty(RevisionDrafting.DateErrors(draft, contract, initial, RevisionDrafting.PayloadOf(initial) with { SignedOn = today, EffectiveFrom = new DateOnly(2026, 10, 1) }, today));
    }

    [Fact]
    public void Termination_needs_a_reason_and_a_date_not_in_the_future()
    {
        var (contract, initial) = Concluded();
        var draft = RevisionDraft.Open(contract, initial, RevisionKind.Termination, 2, Manager, Now);
        var today = new DateOnly(2026, 10, 20);

        var errors = RevisionDrafting.DateErrors(draft, contract, initial, RevisionDrafting.PayloadOf(initial) with { SignedOn = today, EffectiveFrom = today.AddDays(1), Basis = " " }, today);

        Assert.Equal(["effectiveFrom", "basis"], errors.Keys);
    }

    [Fact]
    public void Signed_termination_terminates_the_contract_on_its_effective_date()
    {
        var (contract, initial) = Concluded();
        var termination = Supplementary(contract, initial, RevisionKind.Termination, 2, new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 15), Now.AddDays(25), "Письмо клиента");

        contract.Follow(termination, Manager, Now.AddDays(25), new DateOnly(2026, 10, 20));

        Assert.Equal(ContractStatus.Terminated, contract.Status);
        Assert.Equal(new DateOnly(2026, 10, 15), contract.ClosedOn);
        Assert.Contains("Письмо клиента", contract.History[^1].Comment, StringComparison.Ordinal);
    }

    [Fact]
    public void No_draft_for_a_closed_contract_nor_of_the_initial_kind()
    {
        var (contract, initial) = Concluded();

        Assert.Throws<DomainException>(() => RevisionDraft.Open(contract, initial, RevisionKind.Initial, 2, Manager, Now));
        contract.Terminate(SignedOn, "Отказ", Manager, Now, SignedOn);
        Assert.Throws<ConflictException>(() => RevisionDraft.Open(contract, initial, RevisionKind.Details, 2, Manager, Now));
    }

    [Fact]
    public void Every_save_is_a_new_version_and_a_rollback_marks_where_it_came_from()
    {
        var (contract, initial) = Concluded();
        var draft = RevisionDraft.Open(contract, initial, RevisionKind.Restructuring, 2, Manager, Now);
        var payload = RevisionDrafting.PayloadOf(initial);

        var first = draft.Save(payload, Manager, Now);
        var second = draft.Save(payload with { Basis = "Письмо" }, Manager, Now);
        var rollback = draft.Save(first.Payload, Manager, Now, restoredFrom: 1);

        Assert.Equal([1, 2, 3], new[] { first.Number, second.Number, rollback.Number });
        Assert.Equal(1, rollback.RestoredFrom);
        Assert.Equal(3, draft.LastVersion);
        Assert.Throws<ConflictException>(() => draft.EnsureVersion(2));
    }
}
