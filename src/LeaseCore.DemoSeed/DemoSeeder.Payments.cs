using System.Net.Http.Json;
using LeaseCore.Parties.Endpoints;
using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    private const string Recipient = "ООО «Демо Лизинг»";

    private const string RecipientUnp = "190000099";

    private const string Bank = "ОАО «Демо Банк»";

    private const string Bic = "DEMOBY2X";

    /// <summary>
    /// ORG-16: the head office pays through ЕРИП and its accounts in BYN, EUR and USD; the Гомель region has its own
    /// ЕРИП service and accounts, so Гомель-1 inherits them and the other units inherit the head office's.
    /// </summary>
    private async Task SeedPaymentMethodsAsync(HttpClient admin, CancellationToken ct)
    {
        var units = await GetAsync<List<OrgUnitDto>>(admin, "/api/org-units", ct);
        var hq = units.Single(u => u.ParentId == null);
        if (hq.OwnPayment)
        {
            return;
        }

        log.WriteLine("Оплата: способы головного офиса и Гомельского региона.");
        await SendAsync(admin.PutAsJsonAsync($"/api/org-units/{hq.Id}/payment", new SaveUnitPaymentRequest(Recipient, RecipientUnp, PaymentPurpose.Default,
        [
            new(PaymentMethodKind.Erip, "BYN", ["BYN", "EUR", "USD"], "Финансовые услуги › Лизинг › Демо Лизинг", "4440600"),
            new(PaymentMethodKind.BankTransfer, "BYN", ["BYN", "EUR", "USD"], Account: "BY16DEMO30120000000000000001", BankName: Bank, Bic: Bic),
            new(PaymentMethodKind.BankTransfer, "EUR", ["EUR"], Account: "BY86DEMO30120000000000000002", BankName: Bank, Bic: Bic),
            new(PaymentMethodKind.BankTransfer, "USD", ["USD"], Account: "BY59DEMO30120000000000000003", BankName: Bank, Bic: Bic),
        ]), Json, ct), ct);

        if (units.SingleOrDefault(u => u.Code == "gomel") is { } gomel)
        {
            await SendAsync(admin.PutAsJsonAsync($"/api/org-units/{gomel.Id}/payment", new SaveUnitPaymentRequest(Recipient, RecipientUnp, PaymentPurpose.Default,
            [
                new(PaymentMethodKind.Erip, "BYN", ["BYN", "EUR", "USD"], "Финансовые услуги › Лизинг › Демо Лизинг › Гомель", "4440601"),
                new(PaymentMethodKind.BankTransfer, "BYN", ["BYN", "EUR", "USD"], Account: "BY48DEMO30120000000000000201", BankName: Bank, Bic: Bic),
                new(PaymentMethodKind.BankTransfer, "EUR", ["EUR"], Account: "BY21DEMO30120000000000000202", BankName: Bank, Bic: Bic),
            ]), Json, ct), ct);
        }
    }
}
