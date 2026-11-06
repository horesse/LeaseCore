using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>PAY-1–4, PAY-7, PAY-8 through the API on real PostgreSQL: the account, statement import, the queue, reversal.</summary>
public sealed class BillingTests(ApiFixture api)
{
    // One value for every test here: they share the database and may run at once.
    private const decimal EurRate = 3.45m;

    [Fact]
    public async Task Signing_opens_the_account_with_the_schedule_and_the_commission()
    {
        var (contract, _) = await ConcludeAsync();
        using var accountant = await api.CreateClientAsync("accountant");

        var account = await AccountAsync(accountant, contract.Id);

        var scheduled = contract.Schedule.Lines.Where(l => l.Total > 0).ToList();
        Assert.Equal((contract.Number, "EUR", AllocationStrategy.PenaltiesOverdueCurrent, 0.1m), (account.ContractNumber, account.Currency, account.Strategy, account.PenaltyRatePerDay));
        Assert.Equal(scheduled.Sum(l => l.Total), account.Charges.Where(c => c.Kind != ChargeKind.Commission).Sum(c => c.Amount));
        // SCH-5: a charge falls due on the working day the schedule moved its line to.
        Assert.Equal(scheduled.Select(l => l.Date).Order(), account.Charges.Where(c => c.Kind != ChargeKind.Commission).Select(c => c.DueDate).Order());
        Assert.Equal(account.Charges.Where(c => c.DueDate <= api.Clock.Today).Sum(c => c.Amount), account.Balance.Charged);
        Assert.Equal((0m, 0m, 0m), (account.Balance.Paid, account.Balance.Overdue, account.Balance.Advance));
    }

    [Fact]
    public async Task Statement_lines_are_matched_by_contract_number_or_payer_unp_and_the_rest_waits_in_the_queue()
    {
        var (contract, setup) = await ConcludeAsync();
        using var accountant = await api.CreateClientAsync("accountant");
        await SetRateAsync(contract.SignedOn);
        var account = await AccountAsync(accountant, contract.Id);
        var stranger = TestJson.Unique(9);
        var date = contract.SignedOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        var csv = "Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер\n"
            + $"{date};3 450,00;BYN;{setup.Client.DisplayName};;Оплата по дог. {contract.Number.ToLowerInvariant()} аванс;1\n"
            + $"{date};3450.00;BYN;{setup.Client.DisplayName};{setup.Client.Unp};Лизинговый платёж;2\n"
            + $"{date};1 200,00;BYN;ИП Мельник;{stranger};Оплата по счёту 15;3\n";

        var first = await ImportAsync(accountant, csv);
        var again = await ImportAsync(accountant, csv);

        Assert.Equal((3, 0, 2, 1), (first.Imported, first.Duplicates, first.Matched, first.Unmatched));
        Assert.Equal((0, 3), (again.Imported, again.Duplicates));
        var bound = await accountant.GetJson<PaymentPage>($"/api/payments?contractId={contract.Id}&sort=amount");
        Assert.Equal([PaymentMatch.ContractNumber, PaymentMatch.PayerUnp], bound.Items.Select(p => p.MatchedBy!.Value).Order());
        var (allocated, state) = AdvanceIsDue(account) ? (1_000m, PaymentState.Partial) : (0m, PaymentState.Advance);
        Assert.All(bound.Items, p => Assert.Equal((1_000m, "EUR", allocated, state), (p.ContractAmount, p.ContractCurrency, p.Allocated, p.State)));
        var queue = await accountant.GetJson<PaymentPage>($"/api/payments?unmatched=true&q={stranger}");
        Assert.Equal(PaymentState.Unmatched, Assert.Single(queue.Items).State);

        // PAY-4: the money goes to the advance payment once it falls due (signing on a weekend moves it to Monday);
        // PAY-8: the balance in EUR and what was received in BYN.
        account = await AccountAsync(accountant, contract.Id);
        Assert.Equal((2_000m, 6_900m), (account.Balance.Paid, account.Balance.PaidByn));
        Assert.Equal((2_000m - allocated * 2, allocated * 2), (account.Balance.Advance, account.Charges.Single(c => c.Kind == ChargeKind.Advance).Paid));
    }

    [Fact]
    public async Task A_payment_from_the_queue_is_bound_by_hand_and_allocated_at_once()
    {
        var (contract, _) = await ConcludeAsync();
        using var accountant = await api.CreateClientAsync("accountant");
        await SetRateAsync(contract.SignedOn);
        var account = await AccountAsync(accountant, contract.Id);

        var entered = await accountant.PostJson("/api/payments", new ManualPayment(null, contract.SignedOn, 345m, "BYN", "ООО Неизвестный", null, "Оплата", null))
            .Read<PaymentRow>();
        var bound = await accountant.PostJson($"/api/payments/{entered.Id}/bind", new BindPaymentRequest(contract.Id, null)).Read<PaymentRow>();
        var twice = await accountant.PostJson($"/api/payments/{entered.Id}/bind", new BindPaymentRequest(contract.Id, null));

        Assert.Equal((PaymentState.Unmatched, (long?)null), (entered.State, entered.ContractId));
        var (allocated, state) = AdvanceIsDue(account) ? (100m, PaymentState.Partial) : (0m, PaymentState.Advance);
        Assert.Equal((state, PaymentMatch.Manual, 100m, allocated), (bound.State, bound.MatchedBy!.Value, bound.ContractAmount!.Value, bound.Allocated));
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
    }

    [Fact]
    public async Task Payments_are_entered_by_an_accountant_only_and_are_closed_to_a_partner()
    {
        var (contract, _) = await ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        using var accountant = await api.CreateClientAsync("accountant");
        await AccountAsync(accountant, contract.Id);
        var request = new ManualPayment(contract.Id, contract.SignedOn, 100m, "BYN", "Плательщик", null, null, null);

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostJson("/api/payments", request)).StatusCode);
        Assert.Equal(contract.Number, (await AccountAsync(manager, contract.Id)).ContractNumber);
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync("/api/payments", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync($"/api/billing/contracts/{contract.Id}", TestContext.Current.CancellationToken)).StatusCode);

        var invalid = await accountant.PostJson("/api/payments", request with { Amount = -5, PayerName = "", PayerUnp = "12" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var future = await accountant.PostJson("/api/payments", request with { ValueDate = api.Clock.Today.AddDays(1) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, future.StatusCode);
    }

    [Fact]
    public async Task The_start_page_counts_the_payments_of_today_and_lists_the_unpaid_charges_of_the_week()
    {
        var (contract, _) = await ConcludeAsync();
        using var accountant = await api.CreateClientAsync("accountant");
        var account = await AccountAsync(accountant, contract.Id);
        var before = await accountant.GetJson<HomeBillingDto>("/api/billing/home");

        (await accountant.PostJson("/api/payments", new ManualPayment(null, api.Clock.Today, 12.34m, "BYN", "ООО Главная", null, "Оплата", null))).EnsureSuccessStatusCode();
        var home = await accountant.GetJson<HomeBillingDto>("/api/billing/home");

        Assert.True(home.PaymentsToday > before.PaymentsToday);
        // Other tests enter payments at the same time: the sum only grows by at least this one.
        Assert.True(home.PaidToday.Single(p => p.Currency == "BYN").Amount >= (before.PaidToday.SingleOrDefault(p => p.Currency == "BYN")?.Amount ?? 0m) + 12.34m);
        var due = account.Charges.Where(c => c.Kind != ChargeKind.Penalty && c.DueDate >= api.Clock.Today && c.DueDate < api.Clock.Today.AddDays(7)).ToList();
        Assert.All(home.Week, c => Assert.InRange(c.DueDate, api.Clock.Today, api.Clock.Today.AddDays(6)));
        if (due.Count > 0 && home.Week.Count < 8)
        {
            Assert.Contains(home.Week, c => c.ContractId == contract.Id);
        }

        using var partner = await api.CreateClientAsync("agent.partner");
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync("/api/billing/home", TestContext.Current.CancellationToken)).StatusCode);
    }

    internal async Task<(ContractDto Contract, ApplicationCatalog Setup)> ConcludeAsync()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        return (contract, setup);
    }

    /// <summary>The advance payment falls due at signing, or on the next working day when signed on a day off.</summary>
    private bool AdvanceIsDue(AccountView account) => account.Charges.Single(c => c.Kind == ChargeKind.Advance).DueDate <= api.Clock.Today;

    /// <remarks>
    /// Tests running at once may set the same day's rate together: the upsert then loses the insert race with a 409.
    /// The value is the same for every test, so the second attempt updates the row the other one inserted.
    /// </remarks>
    internal async Task SetRateAsync(DateOnly date)
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var request = new SetExchangeRateRequest("EUR", date, EurRate, 1);
        var response = await admin.PutJson("/api/exchange-rates", request);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            response = await admin.PutJson("/api/exchange-rates", request);
        }

        response.EnsureSuccessStatusCode();
    }

    /// <summary>The account is opened through the outbox once the revision is signed.</summary>
    internal static async Task<AccountView> AccountAsync(HttpClient client, long contractId, DateOnly? on = null)
    {
        var url = $"/api/billing/contracts/{contractId}{(on is { } date ? $"?on={date:yyyy-MM-dd}" : "")}";
        var response = await Eventually.Async(() => client.GetAsync(url, TestContext.Current.CancellationToken), r => r.StatusCode != HttpStatusCode.NotFound);
        return await response.Read<AccountView>();
    }

    internal static async Task<StatementImport> ImportAsync(HttpClient client, string csv, string fileName = "vypiska.csv")
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(file, "file", fileName);
        return await client.PostAsync("/api/payments/import", content, TestContext.Current.CancellationToken).Read<StatementImport>();
    }
}
