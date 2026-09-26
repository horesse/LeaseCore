using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using LeaseCore.Parties.Contracts;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using static LeaseCore.UnitTests.Contracts.ContractFixtures;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>CTR-7: statuses of a contract with business dates; PER-6 compliance as a field of its own; E4 changes.</summary>
public sealed class ContractLifecycleTests
{
    private static readonly DateOnly Today = new(2026, 9, 26);
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 10, 0, 0, TimeSpan.FromHours(3));
    private static readonly Actor Manager = new("m1", "Менеджер");

    private static Contract Signed()
    {
        var inputs = Inputs();
        var snapshot = SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn);
        return Contract.Conclude("AGRO-2026-000001", snapshot, SignedOn, 7, new LTree("hq.minsk.minsk1"), [], Manager, Now);
    }

    [Fact]
    public void Concluded_contract_is_signed_with_the_application_in_its_history()
    {
        var contract = Signed();

        Assert.Equal(ContractStatus.Signed, contract.Status);
        Assert.Equal(170_000m, contract.Cost);
        Assert.Equal(ClientComplianceStatus.Approved, contract.Compliance);
        var first = Assert.Single(contract.History);
        Assert.Equal(SignedOn, first.On);
        Assert.Contains("З-2026-000231", first.Comment, StringComparison.Ordinal);
    }

    [Fact]
    public void Signed_goes_active_and_then_closes_once()
    {
        var contract = Signed();

        contract.Activate(SignedOn.AddDays(1), "Акт передачи", Manager, Now, Today);
        contract.BuyOut(Today, null, Manager, Now, Today);

        Assert.Equal(ContractStatus.BoughtOut, contract.Status);
        Assert.Equal(SignedOn.AddDays(1), contract.ActivatedOn);
        Assert.Equal(Today, contract.ClosedOn);
        Assert.Equal(3, contract.Version);
        Assert.Equal([ContractStatus.Signed, ContractStatus.Active, ContractStatus.BoughtOut], contract.History.Select(h => h.Status));
        Assert.Throws<ConflictException>(() => contract.Complete(Today, null, Manager, Now, Today));
    }

    [Fact]
    public void Contract_that_is_not_in_force_cannot_be_completed()
    {
        Assert.Throws<ConflictException>(() => Signed().Complete(Today, null, Manager, Now, Today));
    }

    [Fact]
    public void Termination_needs_a_reason()
    {
        var contract = Signed();

        Assert.Throws<DomainException>(() => contract.Terminate(Today, " ", Manager, Now, Today));
        contract.Terminate(Today, "Отказ клиента", Manager, Now, Today);

        Assert.Equal(ContractStatus.Terminated, contract.Status);
        Assert.Equal("Отказ клиента", contract.History[^1].Comment);
    }

    [Fact]
    public void Dates_are_not_before_signing_nor_handover_nor_in_the_future()
    {
        var contract = Signed();

        Assert.Throws<DomainException>(() => contract.Activate(SignedOn.AddDays(-1), null, Manager, Now, Today));
        Assert.Throws<DomainException>(() => contract.Activate(Today.AddDays(1), null, Manager, Now, Today));
        contract.Activate(Today, null, Manager, Now, Today);
        Assert.Throws<DomainException>(() => contract.Complete(SignedOn, null, Manager, Now, Today));
    }

    [Fact]
    public void Stale_version_is_a_conflict()
    {
        var contract = Signed();
        contract.Activate(Today, null, Manager, Now, Today);

        Assert.Throws<ConflictException>(() => contract.EnsureVersion(1));
        contract.EnsureVersion(2);
    }

    [Fact]
    public void Older_compliance_decision_does_not_overwrite_a_newer_one()
    {
        var contract = Signed();

        Assert.True(contract.FollowCompliance(ClientComplianceStatus.Rejected, Now.AddHours(2)));
        Assert.False(contract.FollowCompliance(ClientComplianceStatus.Approved, Now.AddHours(1)));

        Assert.Equal(ClientComplianceStatus.Rejected, contract.Compliance);
        Assert.Equal(ContractStatus.Signed, contract.Status);
    }

    [Fact]
    public void Nothing_changed_since_signing_means_no_changes()
    {
        var inputs = Inputs();
        var snapshot = SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn);
        var parties = PartyCards.ToDictionary(p => p.Id, Summary);
        var today = new DictionaryNames(Today, new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>
        {
            ["colors"] = [new("green", "Зелёный"), new("red", "Красный")],
            ["legal-forms"] = [new("ooo", "Общество с ограниченной ответственностью")],
        });

        Assert.Empty(ContractChanges.Compare(snapshot, parties, today, null));
    }

    [Fact]
    public void Renamed_client_changed_dictionary_and_new_product_version_are_reported()
    {
        var inputs = Inputs();
        var snapshot = SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn);
        var parties = PartyCards.ToDictionary(p => p.Id, Summary);
        parties[1] = parties[1] with { DisplayName = "ООО «Альфа Агро Плюс»" };
        var today = new DictionaryNames(Today, new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>
        {
            ["colors"] = [new("green", "Изумрудный")],
            ["legal-forms"] = [new("ooo", "Общество с ограниченной ответственностью")],
        });

        var changes = ContractChanges.Compare(snapshot, parties, today, Product with { ProductVersionId = 101, Number = 2, ValidFrom = Today });

        var client = Assert.Single(changes, c => c.Path == "client");
        Assert.Equal(("ООО «Альфа Агро»", "ООО «Альфа Агро Плюс»"), (client.Then, client.Now));
        Assert.Contains(changes, c => c.Path == "dictionary:colors:green" && c.Now == "Изумрудный");
        Assert.Contains(changes, c => c.Path == "dictionary:colors:red" && c.Now == "запись больше не действует");
        Assert.Contains(changes, c => c.Path == "product" && c.Now.Contains("версия 2", StringComparison.Ordinal));
        Assert.Equal("Зелёный", snapshot.Dictionaries.Single(d => d.Code == "green").Name);
    }

    private static PartySummary Summary(PartySnapshot p) =>
        new(p.Id, p.Type, p.DisplayName, p.Unp, true, true, false, p.Compliance);
}
