using System.Net;
using DocumentFormat.OpenXml.Packaging;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>PAY-10: one payment between two contracts of one client, and the overpayment returned; PAY-11: the reconciliation act.</summary>
public sealed class SplitAndRefundTests(ApiFixture api)
{
    private const decimal EurRate = 3.45m;

    [Fact]
    public async Task Payment_of_a_client_is_split_between_its_contracts_and_the_overpayment_is_refunded()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        var first = await manager.PostJson("/api/contracts", new ConcludeContractRequest((await setup.ApproveApplicationAsync(api)).Id, null)).Read<ContractDto>();
        var second = await manager.PostJson("/api/contracts", new ConcludeContractRequest((await setup.ApproveApplicationAsync(api)).Id, null)).Read<ContractDto>();
        var other = await new BillingTests(api).ConcludeAsync();
        await new BillingTests(api).SetRateAsync(first.SignedOn);
        var dueFirst = DueNow(await BillingTests.AccountAsync(accountant, first.Id), first.SignedOn);
        var dueSecond = DueNow(await BillingTests.AccountAsync(accountant, second.Id), first.SignedOn);
        await BillingTests.AccountAsync(accountant, other.Contract.Id);

        // The client's UNP fits both contracts, so the payment waits in the queue.
        var (partFirst, partSecond) = ((dueFirst + 100m) * EurRate, (dueSecond + 500m) * EurRate);
        var payment = await accountant.PostJson("/api/payments", new ManualPayment(
            null, first.SignedOn, partFirst + partSecond, "BYN", setup.Client.DisplayName, setup.Client.Unp, "Оплата по договорам", null)).Read<PaymentRow>();
        var foreign = await accountant.PostJson($"/api/payments/{payment.Id}/split", new SplitPaymentRequest([new(first.Id, partFirst), new(other.Contract.Id, partSecond)]));
        var wrongSum = await accountant.PostJson($"/api/payments/{payment.Id}/split", new SplitPaymentRequest([new(first.Id, partFirst), new(second.Id, partSecond - 1)]));
        var parts = await accountant.PostJson($"/api/payments/{payment.Id}/split", new SplitPaymentRequest([new(first.Id, partFirst), new(second.Id, partSecond)]))
            .Read<List<PaymentRow>>();
        var again = await accountant.PostJson($"/api/payments/{payment.Id}/split", new SplitPaymentRequest([new(first.Id, partFirst), new(second.Id, partSecond)]));
        var parent = (await accountant.GetJson<PaymentPage>($"/api/payments?q={setup.Client.Unp}")).Items.Single(p => p.Id == payment.Id);

        Assert.Equal(PaymentState.Unmatched, payment.State);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongSum.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(PaymentState.Split, parent.State);
        Assert.Equal([(first.Id, dueFirst + 100m), (second.Id, dueSecond + 500m)], parts.Select(p => (p.ContractId!.Value, p.ContractAmount!.Value)));
        Assert.All(parts, p => Assert.Equal((PaymentSource.Split, PaymentMatch.Manual), (p.Source, p.MatchedBy!.Value)));
        var account = await BillingTests.AccountAsync(accountant, second.Id);
        Assert.Equal(500m, account.Balance.Advance);

        // The overpayment on the second contract goes back to the client, no more than lies on the account.
        using var managerDenied = await api.CreateClientAsync("minsk1.manager");
        var denied = await managerDenied.PostJson($"/api/billing/contracts/{second.Id}/refunds", new RefundRequest(100m, "Заявление клиента"));
        var tooMuch = await accountant.PostJson($"/api/billing/contracts/{second.Id}/refunds", new RefundRequest(600m, "Заявление клиента"));
        var refund = await accountant.PostJson($"/api/billing/contracts/{second.Id}/refunds", new RefundRequest(200m, "Заявление клиента от 27.09")).Read<RefundView>();
        var after = await BillingTests.AccountAsync(accountant, second.Id);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooMuch.StatusCode);
        Assert.Contains("вернуть можно не больше", await tooMuch.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal((200m, 200m * EurRate), (refund.Amount, refund.BynAmount));
        Assert.Equal(300m, after.Balance.Advance);
        Assert.Equal(account.Balance.Paid - 200m, after.Balance.Paid);
        Assert.Equal(200m, Assert.Single(after.Payments, p => p.Refunded > 0).Refunded);
        Assert.Equal("Заявление клиента от 27.09", Assert.Single(after.Refunds).Reason);

        // PAY-11: the act for the contract's life so far closes with the account's charged minus paid, the refund a debit.
        var today = after.Balance.Date;
        var act = await accountant.GetJson<ReconciliationView>($"/api/billing/contracts/{second.Id}/reconciliation?from={second.SignedOn:yyyy-MM-dd}&to={today:yyyy-MM-dd}");
        var docx = await accountant.GetAsync($"/api/billing/contracts/{second.Id}/reconciliation.docx?from={second.SignedOn:yyyy-MM-dd}&to={today:yyyy-MM-dd}", TestContext.Current.CancellationToken);
        using var word = WordprocessingDocument.Open(await docx.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken), false);
        var text = word.MainDocumentPart!.Document!.Body!.InnerText;

        Assert.Equal(0m, act.Act.Opening);
        Assert.Equal(after.Balance.Charged - after.Balance.Paid, act.Act.Closing);
        Assert.Contains(act.Act.Lines, l => l.Document.StartsWith("Возврат переплаты", StringComparison.Ordinal) && l.Debit == 200m);
        Assert.Equal("ООО «ЛизКор»", act.LessorName);
        Assert.Contains("Акт сверки взаимных расчётов", text, StringComparison.Ordinal);
        Assert.Contains($"по договору лизинга № {second.Number}", text, StringComparison.Ordinal);
        Assert.Contains("переплата", text, StringComparison.Ordinal);
        var pdf = await accountant.GetByteArrayAsync($"/api/billing/contracts/{second.Id}/reconciliation.pdf?from={second.SignedOn:yyyy-MM-dd}&to={today:yyyy-MM-dd}", TestContext.Current.CancellationToken);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    /// <summary>What falls due by the payment date: the advance and the commission, or nothing when signed on a day off.</summary>
    private static decimal DueNow(AccountView account, DateOnly on) => account.Charges.Where(c => c.DueDate <= on).Sum(c => c.Amount);
}
