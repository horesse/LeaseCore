using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>Design A10: an entry of the journal as a person reads it.</summary>
public sealed class AuditSectionsTests
{
    [Theory]
    [InlineData("auth.SignIn", AuditSection.SignIn)]
    [InlineData("auth.Account", AuditSection.Accounts)]
    [InlineData("parties.AccessRole", AuditSection.Roles)]
    [InlineData("parties.AccessAssignment", AuditSection.Access)]
    [InlineData("parties.Employee", AuditSection.Structure)]
    [InlineData("parties.Party", AuditSection.Parties)]
    [InlineData("parties.SomethingNew", AuditSection.Parties)]
    [InlineData("contracts.Contract", AuditSection.Contracts)]
    [InlineData("billing.Allocation", AuditSection.Payments)]
    [InlineData("reference.ExchangeRate", AuditSection.Reference)]
    [InlineData("locks.Lock", AuditSection.Other)]
    public void Every_entity_falls_into_one_section(string entity, AuditSection section) => Assert.Equal(section, AuditSections.SectionOf(entity));

    [Fact]
    public void The_filter_of_a_section_finds_exactly_the_entities_of_the_section()
    {
        string[] entities = ["auth.SignIn", "auth.Account", "parties.AccessRole", "parties.AccessAssignment", "parties.Employee", "parties.Party", "parties.New", "contracts.Contract"];
        foreach (var section in Enum.GetValues<AuditSection>())
        {
            var (named, schemas, except) = AuditSections.FilterOf(section);
            var found = entities.Where(e => named.Contains(e) || (schemas.Contains(e.Split('.')[0]) && !except.Contains(e)));
            Assert.Equal(entities.Where(e => AuditSections.SectionOf(e) == section), found);
        }
    }

    [Fact]
    public void What_was_done_agrees_with_the_noun()
    {
        Assert.Equal("Договор изменён", AuditSections.What("contracts.Contract", AuditAction.Modified, []));
        Assert.Equal("Роль создана", AuditSections.What("parties.AccessRole", AuditAction.Added, []));
        Assert.Equal("Лицо удалено", AuditSections.What("parties.Party", AuditAction.Deleted, []));
        Assert.Equal("Договор: Заключён", AuditSections.What("contracts.Contract", AuditAction.Recorded, [new AuditChange("Событие", null, "Заключён")]));
        Assert.Equal(
            "Учётная запись: заблокирована",
            AuditSections.What("auth.Account", AuditAction.Recorded, [new AuditChange("Заблокирована", null, null), new AuditChange("Login", null, "g.gomelsky")]));
    }

    [Fact]
    public void The_detail_shows_the_record_and_its_first_changes()
    {
        Assert.Equal(
            "№ 148 · Rate: 9 → 8.75 · Status: Active · Document: изменено …",
            AuditSections.Detail(
                "contracts.Contract",
                148,
                [
                    new AuditChange("Rate", "9", "8.75"), new AuditChange("Status", null, "Active"), new AuditChange("Document", null, null, Opaque: true),
                    new AuditChange("Phone", null, "***", MaskMode.Full),
                ]));
        Assert.Equal("g.gomelsky — 5 неудачных входов", AuditSections.Detail(
            "auth.Account", null, [new AuditChange("Заблокирована", null, "5 неудачных входов"), new AuditChange("Login", null, "g.gomelsky")]));
    }
}
