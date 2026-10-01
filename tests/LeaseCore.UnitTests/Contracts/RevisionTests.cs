using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using static LeaseCore.UnitTests.Contracts.ContractFixtures;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>CTR-3–6: kinds of supplementary agreement, dates of a revision, the contract on a date, the diff.</summary>
public sealed class RevisionTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 25, 12, 0, 0, TimeSpan.FromHours(3));
    private static (Contract Contract, Revision Initial) Concluded() => ContractFixtures.Concluded(Now);

    [Fact]
    public void E6_contract_on_the_15th_differs_from_what_we_knew_on_the_15th()
    {
        var (contract, initial) = Concluded();
        var signedOn20th = new DateTimeOffset(2026, 10, 20, 15, 0, 0, TimeSpan.FromHours(3));
        var (_, restructuring) = Supplementary(contract, initial, RevisionKind.Restructuring, new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 1), signedOn20th);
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
        var (afterFirst, first) = Supplementary(contract, initial, RevisionKind.Details, new DateOnly(2026, 10, 5), effective, Now.AddDays(10));
        var (afterSecond, second) = Supplementary(afterFirst, first, RevisionKind.Participants, new DateOnly(2026, 10, 6), effective, Now.AddDays(11));

        Assert.Same(second, RevisionTimeline.InForce([initial, second, first], effective));
        Assert.Same(second, RevisionTimeline.Latest([initial, second, first]));
        Assert.Equal([1, 2, 3], afterSecond.Revisions.Select(r => r.Number));
        Assert.Equal(3, afterSecond.DocumentVersion);
    }

    [Fact]
    public void A_revision_effective_in_the_future_is_not_the_current_one_yet()
    {
        var (contract, initial) = Concluded();
        var (_, future) = Supplementary(contract, initial, RevisionKind.Details, new DateOnly(2026, 9, 26), new DateOnly(2026, 12, 1), Now.AddDays(1));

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
        var today = new DateOnly(2026, 10, 20);

        var errors = RevisionDrafting.DateErrors(RevisionKind.Restructuring, contract, initial, RevisionDrafting.PayloadOf(initial) with { SignedOn = today.AddDays(1), EffectiveFrom = SignedOn.AddDays(-1) }, today);

        Assert.Equal(["signedOn", "effectiveFrom"], errors.Keys);
        Assert.Empty(RevisionDrafting.DateErrors(RevisionKind.Restructuring, contract, initial, RevisionDrafting.PayloadOf(initial) with { SignedOn = today, EffectiveFrom = new DateOnly(2026, 10, 1) }, today));
    }

    [Fact]
    public void Termination_needs_a_reason_and_a_date_not_in_the_future()
    {
        var (contract, initial) = Concluded();
        var today = new DateOnly(2026, 10, 20);

        var errors = RevisionDrafting.DateErrors(RevisionKind.Termination, contract, initial, RevisionDrafting.PayloadOf(initial) with { SignedOn = today, EffectiveFrom = today.AddDays(1), Basis = " " }, today);

        Assert.Equal(["effectiveFrom", "basis"], errors.Keys);
    }

    [Fact]
    public void Signed_termination_terminates_the_contract_on_its_effective_date()
    {
        var (contract, initial) = Concluded();
        (contract, _) = Supplementary(contract, initial, RevisionKind.Termination, new DateOnly(2026, 10, 20), new DateOnly(2026, 10, 15), Now.AddDays(25), "Письмо клиента");

        Assert.Equal(ContractStatus.Terminated, contract.Status);
        Assert.Equal(new DateOnly(2026, 10, 15), contract.ClosedOn);
        Assert.Contains("Письмо клиента", contract.History[^1].Comment, StringComparison.Ordinal);
    }

    [Fact]
    public void No_draft_for_a_closed_contract_nor_of_the_initial_kind()
    {
        var (contract, initial) = Concluded();

        Assert.Throws<DomainException>(() => contract.OpenDraft(100, initial, RevisionKind.Initial, Manager, Now));
        var terminated = contract.After(contract.Terminate(SignedOn, "Отказ", Manager, Now, SignedOn));
        Assert.Throws<ConflictException>(() => terminated.OpenDraft(100, initial, RevisionKind.Details, Manager, Now));
    }

    [Fact]
    public void A_contract_has_one_open_draft()
    {
        var (contract, initial) = Concluded();
        var opened = contract.After(contract.OpenDraft(100, initial, RevisionKind.Details, Manager, Now));

        Assert.Equal(2, opened.Draft!.Number);
        Assert.Throws<ConflictException>(() => opened.OpenDraft(101, initial, RevisionKind.Restructuring, Manager, Now));
        Assert.Null(opened.After(opened.DiscardDraft(Manager, Now)).Draft);
    }

    [Fact]
    public void Every_save_is_a_new_version_and_a_rollback_marks_where_it_came_from()
    {
        var (contract, initial) = Concluded();
        contract = contract.After(contract.OpenDraft(100, initial, RevisionKind.Restructuring, Manager, Now));
        var payload = RevisionDrafting.PayloadOf(initial);

        var first = contract.Draft!.Save(payload, Manager, Now);
        contract = contract.After(first);
        var second = contract.Draft!.Save(payload with { Basis = "Письмо" }, Manager, Now);
        contract = contract.After(second);
        var rollback = contract.Draft!.Save(first.Payload, Manager, Now, restoredFrom: 1);
        contract = contract.After(rollback);

        Assert.Equal([1, 2, 3], new[] { first.Version, second.Version, rollback.Version });
        Assert.Equal(1, rollback.RestoredFrom);
        Assert.Equal(3, contract.Draft!.LastVersion);
        Assert.Equal([null, null, 1], contract.Draft.Versions.Select(v => v.RestoredFrom));
        Assert.Throws<ConflictException>(() => contract.Draft.EnsureVersion(2));
    }

    [Fact]
    public void A_rate_change_while_a_draft_is_open_moves_the_drafts_number()
    {
        var (contract, initial) = Concluded();
        contract = contract.After(contract.OpenDraft(100, initial, RevisionKind.Details, Manager, Now));

        contract = contract.After(contract.ChangeRate(11, SignedOn, SignedOn, initial.Snapshot, initial.Schedule, "Ставка", Now));

        Assert.Equal([1, 2], contract.Revisions.Select(r => r.Number));
        Assert.Equal(3, contract.Draft!.Number);
    }
}
