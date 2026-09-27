using System.Globalization;
using System.Net;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Search.Index;
using SearchPage = LeaseCore.Search.Endpoints.PagedResult<LeaseCore.Search.Endpoints.ContractHit>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>SRC-4: each register as xlsx with the filters of the screen; E7 and ORG-9 hold in the file too.</summary>
public sealed class RegisterExportTests(ApiFixture api)
{
    [Fact]
    public async Task Registers_export_the_filtered_rows_and_a_partner_file_has_no_overdue_and_masks_compliance()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        using var partner = await api.CreateClientAsync("agent.partner");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        var byProduct = new ContractSearchRequest(ProductIds: [setup.ProductId]);
        await Eventually.Async(() => manager.PostJson("/api/search/contracts", byProduct).Read<SearchPage>(), r => r.Total == 1);
        await accountant.PostJson("/api/payments", new ManualPayment(
            null, contract.SignedOn, 1234.5m, "BYN", setup.Client.DisplayName, setup.Client.Unp, "Оплата за технику", null)).Read<PaymentRow>();

        var contracts = await manager.PostJson("/api/search/contracts/export", byProduct);
        var contractRows = TestXlsx.Rows(await Bytes(contracts));
        var applications = TestXlsx.Rows(await Bytes(await manager.GetAsync($"/api/applications/export?number={application.Number}", Ct)));
        var parties = TestXlsx.Rows(await Bytes(await manager.GetAsync($"/api/parties/export?search={setup.Client.Unp}", Ct)));
        var payments = TestXlsx.Rows(await Bytes(await accountant.GetAsync($"/api/payments/export?q={setup.Client.Unp}", Ct)));

        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", contracts.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("Договоры ", contracts.Content.Headers.ContentDisposition!.FileNameStar, StringComparison.Ordinal);
        Assert.Equal(2, contractRows.Count);
        var row = TestXlsx.Record(contractRows, 1);
        Assert.Equal((contract.Number, "Подписан", "одобрен", setup.Client.DisplayName), (row["Номер"], row["Статус"], row["Комплаенс"], row["Клиент"]));
        Assert.Equal(contract.SignedOn.ToDateTime(TimeOnly.MinValue).ToOADate().ToString(CultureInfo.InvariantCulture), row["Дата"]);
        Assert.Contains("Просрочка", contractRows[0]);
        Assert.Equal(application.Number, Assert.Single(applications.Skip(1))[0]);
        Assert.Equal(setup.Client.DisplayName, TestXlsx.Record(parties, 1)["Наименование"]);
        Assert.Equal(2, parties.Count);
        var payment = TestXlsx.Record(payments, 1);
        Assert.Equal(("1234.5", "BYN", "Оплата за технику", setup.Client.DisplayName), (payment["Сумма"], payment["Валюта"], payment["Назначение"], payment["Плательщик"]));

        // E7: the partner exports only what it sees, never the overdue; ORG-9: without pii.read the compliance is masked.
        var partnerRows = TestXlsx.Rows(await Bytes(await partner.PostJson("/api/search/contracts/export", new ContractSearchRequest())));
        var overdue = await partner.PostJson("/api/search/contracts/export", byProduct with { Overdue = true });
        var partnerPayments = await partner.GetAsync("/api/payments/export", Ct);

        Assert.DoesNotContain("Просрочка", partnerRows[0]);
        Assert.DoesNotContain(partnerRows.Skip(1), r => r[0] == contract.Number);
        Assert.All(partnerRows.Skip(1), r => Assert.Equal("***", TestXlsx.Record(partnerRows, partnerRows.IndexOf(r))["Комплаенс"]));
        Assert.Equal(HttpStatusCode.Forbidden, overdue.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, partnerPayments.StatusCode);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<byte[]> Bytes(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.RequestUri}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }
}
