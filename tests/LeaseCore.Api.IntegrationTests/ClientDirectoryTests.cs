using System.Net;
using System.Text.Json;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-13: every employee finds every client as a card (who it is, which unit serves it, whether checks passed), and
/// nothing more; the full card stays with the serving unit and above. Partners have no directory.
/// </summary>
public sealed class ClientDirectoryTests(ApiFixture api)
{
    [Fact]
    public async Task Every_employee_sees_the_card_of_a_client_of_another_unit_and_only_the_card()
    {
        var ct = TestContext.Current.CancellationToken;
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var party = await minsk1.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out var lastName)).Read<PartyDto>();

        var page = await gomel1.GetJson<ClientDirectoryPage>($"/api/parties/directory?search={lastName}");
        var card = Assert.Single(page.Items);
        Assert.Equal(party.Id, card.Id);
        Assert.Equal($"{lastName} И. П.", card.Name);
        Assert.False(card.Own);
        Assert.False(card.ChecksPassed);
        Assert.Equal(card.UnitId, party.OwnerUnitId);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel1.GetAsync($"/api/parties/{party.Id}", ct)).StatusCode);

        // The card is a closed list of fields: nothing of the document, contacts or full name gets out.
        var json = await gomel1.GetStringAsync($"/api/parties/{party.Id}/card", ct);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(
            ["checksPassed", "id", "kind", "name", "own", "unitId", "unitName", "unp", "viaPartner"],
            document.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Иван", json, StringComparison.Ordinal);

        Assert.True((await minsk1.GetJson<ClientCardDto>($"/api/parties/{party.Id}/card")).Own);
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync("/api/parties/directory", ct)).StatusCode);
    }
}
