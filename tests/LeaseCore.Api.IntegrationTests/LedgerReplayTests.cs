using System.Net;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>PAY-7 on a ledger that needs its charges due: the clock moves to the due date, so these run alone.</summary>
[Collection(nameof(ClockCollection))]
public sealed class LedgerReplayTests(ApiFixture api)
{
    [Fact]
    public async Task Reversal_keeps_the_allocations_and_cancels_them_with_reversing_records()
    {
        var billing = new BillingTests(api);
        var (contract, _) = await billing.ConcludeAsync();
        using var accountant = await api.CreateClientAsync("accountant");
        using var admin = await api.CreateClientAsync("hq.admin");
        var advance = (await BillingTests.AccountAsync(accountant, contract.Id)).Charges.Single(c => c.Kind == ChargeKind.Advance);

        // Signed on a day off, the advance falls due on the next working day: the payment comes then.
        api.Clock.MoveTo(advance.DueDate);
        await billing.SetRateAsync(advance.DueDate);
        var payment = await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, advance.DueDate, 3_450m, "BYN", "Плательщик", null, null, null))
            .Read<PaymentRow>();

        Assert.Equal((PaymentState.Partial, 1_000m), (payment.State, payment.Allocated));
        // ORG-21: the one who entered the payment does not reverse it; another accountant does.
        var own = await accountant.PostJson($"/api/payments/{payment.Id}/reverse", new ReversePaymentRequest("Ошибочно зачислен"));
        var noReason = await admin.PostJson($"/api/payments/{payment.Id}/reverse", new ReversePaymentRequest(" "));
        var reversed = await admin.PostJson($"/api/payments/{payment.Id}/reverse", new ReversePaymentRequest("Ошибочно зачислен")).Read<PaymentRow>();
        var twice = await admin.PostJson($"/api/payments/{payment.Id}/reverse", new ReversePaymentRequest("Ещё раз"));

        Assert.Empty(payment.Actions);
        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
        Assert.Empty(reversed.Actions);
        Assert.Equal(PaymentState.Reversed, reversed.State);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        var account = await BillingTests.AccountAsync(accountant, contract.Id);
        var view = Assert.Single(account.Payments);
        Assert.DoesNotContain(account.Payments, p => p.ReversedAt is null);
        Assert.Equal(("Ошибочно зачислен", 1), (view.ReversalReason, view.Reversals));
        Assert.Empty(view.Allocations);
        Assert.Equal((0m, 0m), (account.Balance.Paid, account.Charges.Sum(c => c.Paid)));
    }
}
