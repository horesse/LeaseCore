using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.DemoSeed;

public sealed partial class DemoSeeder
{
    private sealed partial class OperationsSeed
    {
        private async Task SeedStatementAsync(PartyDto client, ContractDto active, ContractDto pending, CancellationToken ct)
        {
            const string paymentMark = "ДЕМО-ОПС-ВЫПИСКА";
            const string splitPurpose = "ДЕМО-ОПС-ВЫПИСКА | Оплата по двум договорам";
            await WaitForAccountAsync(accountant, active.Id, ct);
            await WaitForAccountAsync(accountant, pending.Id, ct);
            var query = $"/api/payments?q={Uri.EscapeDataString(paymentMark)}";
            var saved = await GetAsync<PaymentPage>(accountant, query, ct);
            var statementDate = saved.Items.FirstOrDefault(p => p.Source == PaymentSource.Statement)?.ValueDate
                ?? (active.SignedOn < pending.SignedOn ? pending.SignedOn : active.SignedOn);
            using var rate = await admin.GetAsync($"/api/exchange-rates/effective?currency=EUR&date={Date(statementDate)}", ct);
            if (rate.StatusCode == HttpStatusCode.NotFound)
            {
                await SendAsync(admin.PutAsJsonAsync("/api/exchange-rates",
                    new SetExchangeRateRequest("EUR", statementDate, EurRate, 1, "Демо-курс"), Json, ct), ct);
                _changed = true;
            }
            else
            {
                await EnsureAsync(rate, ct);
            }

            const string statementFile = "Демо — лизинговые операции.csv";
            var csv = "Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер\n"
                + StatementLine(statementDate, 12_000, client.DisplayName, client.Unp, $"{paymentMark} | Аванс по {active.Number}", "ДЕМО-001")
                + StatementLine(statementDate, 11_000, client.DisplayName, client.Unp, splitPurpose, "ДЕМО-002")
                + StatementLine(statementDate, 1_540.70m, "ООО «Демо Неопознанный платёж»", null, $"{paymentMark} | Аванс по счёту 708", "ДЕМО-003");
            if (saved.Items.Count(p => p.Source == PaymentSource.Statement && p.StatementFile == statementFile) < 3)
            {
                using var form = new MultipartFormDataContent();
                var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
                content.Headers.ContentType = new("text/csv");
                form.Add(content, "file", statementFile);
                var result = await ReadAsync<StatementImport>(await accountant.PostAsync("/api/payments/import", form, ct), ct);
                _changed |= result.Imported > 0;
                saved = await GetAsync<PaymentPage>(accountant, query, ct);
            }

            var split = saved.Items.SingleOrDefault(p => p.Source == PaymentSource.Statement && p.Purpose == splitPurpose);
            if (split?.Actions.Contains(PaymentAction.Split) == true)
            {
                await PostAsync<List<PaymentRow>>(accountant, $"/api/payments/{split.Id}/split",
                    new SplitPaymentRequest([new(active.Id, 5_000), new(pending.Id, 6_000)]), ct);
            }

            var contactsUrl = $"/api/billing/contracts/{active.Id}/contacts";
            var contacts = await GetAsync<List<CollectionContactView>>(accountant, contactsUrl, ct);
            if (contacts.Count == 0)
            {
                var promised = today.AddDays(5);
                await PostAsync<CollectionContactView>(accountant, contactsUrl, new RecordContactRequest(ContactMethod.Call,
                    "Учебный пример. Клиент подтвердил, что перечислит оставшуюся часть аванса после отгрузки.",
                    promised, 4_000, promised.AddDays(1), "Сверить поступление с выпиской и при необходимости перезвонить"), ct);
            }
        }

        private static string StatementLine(DateOnly date, decimal amount, string payer, string? unp, string purpose, string number) =>
            string.Create(CultureInfo.InvariantCulture, $"{date:yyyy-MM-dd};{amount:0.00};BYN;\"{payer.Replace("\"", "\"\"")}\";{unp};{purpose};{number}\n");
    }
}
