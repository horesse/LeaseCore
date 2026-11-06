using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using LeaseCore.Billing.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Endpoints;
using LeaseCore.Informing.Planning;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Informing through the API on real PostgreSQL, Kafka and an SMTP server (Mailpit): a subscription writes to the
/// client on an event of the contract, a dated one on the day counted from a charge, and the journal keeps what went.
/// Subscriptions are company-wide, so each test binds its own to the product it creates: tests running at once never
/// write to each other's contracts.
/// </summary>
public sealed class InformingTests(ApiFixture api)
{
    [Fact]
    public async Task A_concluded_contract_writes_to_the_client_at_once_with_the_tags_filled_and_the_file_attached()
    {
        var email = $"client{TestJson.Unique(8)}@example.by";
        var setup = await ApplicationCatalog.ArrangeAsync(api, clientEmail: email);
        using var admin = await api.CreateClientAsync("hq.admin");
        var template = await admin.PostJson("/api/informing/templates", new TemplateRequest(
            $"Договор заключён {TestJson.Unique(6)}",
            "Договор {{contract.number}} заключён",
            "Здравствуйте, {{client.name}}!\n\nДоговор {{contract.number}} от {{contract.date}} на {{contract.cost}} {{contract.currency}} заключён.")).Read<TemplateDto>();
        var file = await UploadAsync(admin, "rekvizity.pdf", "%PDF-1.4 test"u8.ToArray());
        var sends = await admin.PostJson("/api/informing/subscriptions", Subscription(
            "Договор заключён", InformingEvent.ContractConcluded, template.Id, setup.ProductId,
            attachments: [new AttachmentSpec(AttachmentKind.File, AttachmentFormat.Pdf, file.Id)])).Read<SubscriptionDto>();
        var skips = await admin.PostJson("/api/informing/subscriptions", Subscription(
            "Только крупные", InformingEvent.ContractConcluded, template.Id, setup.ProductId,
            conditions: [new ConditionRow("contract.cost", "gt", "100000000")])).Read<SubscriptionDto>();

        var contract = await ConcludeAsync(setup);

        var letters = await Eventually.Async(
            () => admin.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}"),
            p => p.Items.Count == 2 && p.Items.All(l => l.Status != LetterStatus.Queued));
        var sent = letters.Items.Single(l => l.SubscriptionId == sends.Id);
        var skipped = letters.Items.Single(l => l.SubscriptionId == skips.Id);
        Assert.Equal((LetterStatus.Sent, $"Договор {contract.Number} заключён", email, 1), (sent.Status, sent.Subject, sent.Recipient, sent.Files));
        Assert.Equal(LetterStatus.Skipped, skipped.Status);
        Assert.Contains("Стоимость предметов больше 100000000", skipped.Reason, StringComparison.Ordinal);

        var letter = await admin.GetJson<LetterDto>($"/api/informing/letters/{sent.Id}");
        Assert.Contains($"Здравствуйте, {setup.Client.DisplayName}!", letter.Body, StringComparison.Ordinal);
        Assert.Contains($"от {contract.SignedOn:dd.MM.yyyy} на 170", letter.Body, StringComparison.Ordinal);
        Assert.Equal("rekvizity.pdf", Assert.Single(letter.Files).Name);

        var mail = Assert.Single(await MailsToAsync(email));
        Assert.Equal(($"Договор {contract.Number} заключён", 1), ((string)mail["Subject"]!, (int)mail["Attachments"]!));

        // ORG-9: the address is masked without pii.read; ORG-4: another branch does not see the letter at all.
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var owner = await api.CreateClientAsync("product.owner");
        Assert.Empty((await gomel.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}")).Items);
        Assert.NotEqual(email, (await owner.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}")).Items.First().Recipient);
    }

    [Fact]
    public async Task A_reminder_of_an_unpaid_charge_waits_for_the_batch_and_goes_with_the_reconciliation_act()
    {
        var email = $"client{TestJson.Unique(8)}@example.by";
        var setup = await ApplicationCatalog.ArrangeAsync(api, clientEmail: email);
        var contract = await ConcludeAsync(setup);
        using var accountant = await api.CreateClientAsync("accountant");
        var account = await BillingTestsAccountAsync(accountant, contract.Id);
        // «Today» of informing is in the time zone of its settings (Minsk by default), not the test machine's.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(api.Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Minsk")).DateTime);
        var next = account.Charges.Where(c => c.Kind != ChargeKind.Commission && c.DueDate >= today).MinBy(c => c.DueDate)!;
        using var admin = await api.CreateClientAsync("hq.admin");
        var template = await admin.PostJson("/api/informing/templates", new TemplateRequest(
            $"Напоминание {TestJson.Unique(6)}",
            "Платёж по договору {{contract.number}}",
            "Срок платежа № {{payment.number}}: {{payment.dueDate}}. К оплате {{payment.toPay}} {{contract.currency}}.")).Read<TemplateDto>();
        var reminder = await admin.PostJson("/api/informing/subscriptions", Subscription(
            "Напоминание о платеже", InformingEvent.PaymentDue, template.Id, setup.ProductId,
            offsetDays: today.DayNumber - next.DueDate.DayNumber,
            mode: DeliveryMode.Batch,
            conditions: [new ConditionRow("payment.paid", "eq", "false")],
            attachments: [new AttachmentSpec(AttachmentKind.ReconciliationAct, AttachmentFormat.Docx, null)])).Read<SubscriptionDto>();

        using var tenant = api.InTenant();
        var job = api.Factory.Services.GetRequiredService<InformingJob>();
        await job.RunAsync(TestContext.Current.CancellationToken);
        await job.RunAsync(TestContext.Current.CancellationToken);

        var queued = Assert.Single((await admin.GetJson<LetterPage>($"/api/informing/letters?subscriptionId={reminder.Id}")).Items);
        Assert.Equal((LetterStatus.Queued, DeliveryMode.Batch, next.DueDate), (queued.Status, queued.Mode, queued.EventDate));
        Assert.True(queued.SendAt > api.Clock.GetUtcNow());

        var released = await admin.PostJson("/api/informing/queue/send", new { }).Read<SendQueueDto>();
        var letter = await Eventually.Async(() => admin.GetJson<LetterDto>($"/api/informing/letters/{queued.Id}"), l => l.Status != LetterStatus.Queued);

        Assert.True(released.Released >= 1);
        Assert.Equal(LetterStatus.Sent, letter.Status);
        Assert.Contains($"Срок платежа № {next.Number}: {next.DueDate:dd.MM.yyyy}.", letter.Body, StringComparison.Ordinal);
        Assert.EndsWith(".docx", Assert.Single(letter.Files).Name, StringComparison.Ordinal);
        Assert.Contains(letter.History, s => s.Text.StartsWith("Принято почтовым сервером", StringComparison.Ordinal));
        var mail = Assert.Single(await MailsToAsync(email));
        Assert.Equal(1, (int)mail["Attachments"]!);

        using var file = await admin.GetAsync($"/api/informing/letters/{queued.Id}/files/1", TestContext.Current.CancellationToken);
        file.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Subscriptions_are_kept_by_an_administrator_and_a_wrong_condition_or_tag_is_shown_by_its_field()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var template = await admin.PostJson("/api/informing/templates", new TemplateRequest(
            $"Статус {TestJson.Unique(6)}", "Договор {{contract.number}}", "Новый статус: {{contract.status}} с {{status.date}}.")).Read<TemplateDto>();

        var forbidden = await manager.PostJson("/api/informing/subscriptions", Subscription("Статус", InformingEvent.ContractStatusChanged, template.Id, 1));
        var badCondition = await admin.PostJson("/api/informing/subscriptions", Subscription(
            "Статус", InformingEvent.ContractStatusChanged, template.Id, 1, conditions: [new ConditionRow("payment.paid", "eq", "false")]));
        var wrongTag = await admin.PostJson("/api/informing/subscriptions", Subscription("Статус", InformingEvent.ContractConcluded, template.Id, 1));
        var unknownTag = await admin.PostJson("/api/informing/templates", new TemplateRequest($"Ошибка {TestJson.Unique(6)}", "Тема", "{{contract.nomer}}"));

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Contains("conditions[0]", await Errors(badCondition));
        Assert.Contains("templateId", await Errors(wrongTag));
        Assert.Contains("body", await Errors(unknownTag));
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/informing/letters", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task A_subscription_for_every_product_is_switched_off_for_one_from_the_product_page()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var template = await admin.PostJson("/api/informing/templates", new TemplateRequest(
            $"Платёж {TestJson.Unique(6)}", "Платёж", "Поступило {{received.amount}} {{received.currency}}.")).Read<TemplateDto>();
        var all = await admin.PostJson("/api/informing/subscriptions", Subscription("Поступил платёж", InformingEvent.PaymentReceived, template.Id, null, enabled: false))
            .Read<SubscriptionDto>();
        const long productId = 987_654_321;

        (await admin.PutJson($"/api/informing/products/{productId}/subscriptions/{all.Id}", new ProductSubscriptionRequest(false))).EnsureSuccessStatusCode();
        var row = (await admin.GetJson<List<ProductSubscriptionDto>>($"/api/informing/products/{productId}/subscriptions")).Single(s => s.Id == all.Id);
        var stored = await admin.GetJson<SubscriptionDto>($"/api/informing/subscriptions/{all.Id}");

        Assert.Equal((true, false), (row.ForAllProducts, row.EnabledForProduct));
        Assert.Equal([productId], stored.ExcludedProductIds);
        (await admin.DeleteAsync($"/api/informing/subscriptions/{all.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_new_stand_has_the_base_letters_switched_off_until_an_administrator_turns_them_on()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var subscriptions = await admin.GetJson<List<SubscriptionRow>>("/api/informing/subscriptions");
        var templates = await admin.GetJson<List<TemplateRow>>("/api/informing/templates");

        foreach (var letter in LeaseCore.Informing.Seeding.BaseLetters.All)
        {
            var subscription = Assert.Single(subscriptions, s => s.Name == letter.Name);
            Assert.False(subscription.Enabled);
            Assert.Equal(letter.Event, subscription.Event);
            Assert.Equal(letter.Name, templates.Single(t => t.Id == subscription.TemplateId).Name);
        }
    }

    [Fact]
    public async Task A_letter_skipped_for_want_of_an_email_goes_by_itself_once_the_client_gets_one()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var admin = await api.CreateClientAsync("hq.admin");
        var template = await admin.PostJson("/api/informing/templates", new TemplateRequest(
            $"Без адреса {TestJson.Unique(6)}", "Договор {{contract.number}} заключён", "Договор {{contract.number}} заключён.")).Read<TemplateDto>();
        var subscription = await admin.PostJson("/api/informing/subscriptions", Subscription(
            "Договор заключён", InformingEvent.ContractConcluded, template.Id, setup.ProductId)).Read<SubscriptionDto>();

        var contract = await ConcludeAsync(setup);
        var skipped = (await Eventually.Async(
            () => admin.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}"),
            p => p.Items.Any(l => l.Status == LetterStatus.Skipped))).Items.Single();
        Assert.True(skipped.AwaitingEmail);
        Assert.Contains(skipped.Id, (await admin.GetJson<LetterPage>($"/api/informing/letters?awaitingEmail=true&subscriptionId={subscription.Id}")).Items.Select(l => l.Id));

        // «Отправить снова» while there is still no address: skipped again, still waiting.
        (await admin.PostJson($"/api/informing/letters/{skipped.Id}/resend", new { })).EnsureSuccessStatusCode();
        await Eventually.Async(
            () => admin.GetJson<LetterDto>($"/api/informing/letters/{skipped.Id}"),
            l => l.Status == LetterStatus.Skipped && l.History.Count(h => h.Text.StartsWith("Пропущено", StringComparison.Ordinal)) == 2);

        // The manager adds an e-mail to the client: the letter goes by itself, composed now, to the new address.
        var email = $"client{TestJson.Unique(8)}@example.by";
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var client = setup.Client;
        (await manager.PutJson($"/api/parties/{client.Id}", new SavePartyRequest(
            client.Kind, null, client.Organization, client.Unp, client.Roles, [.. client.Contacts, new Contact(ContactKind.Email, email)], client.Addresses,
            client.BankAccounts))).EnsureSuccessStatusCode();

        var sent = await Eventually.Async(
            () => admin.GetJson<LetterDto>($"/api/informing/letters/{skipped.Id}"),
            l => l.Status == LetterStatus.Sent);
        Assert.Equal((email, false), (sent.Recipient, sent.AwaitingEmail));
        Assert.Contains(sent.History, h => h.Text.StartsWith("У клиента появился адрес", StringComparison.Ordinal));
        Assert.Equal($"Договор {contract.Number} заключён", (string)Assert.Single(await MailsToAsync(email))["Subject"]!);

        // A letter that was not skipped for want of an address is not resent.
        var resend = await admin.PostJson($"/api/informing/letters/{skipped.Id}/resend", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resend.StatusCode);
    }

    [Fact]
    public async Task The_overview_journal_and_export_count_a_letter_and_a_template_previews_on_the_contract_with_the_signature()
    {
        var email = $"client{TestJson.Unique(8)}@example.by";
        var setup = await ApplicationCatalog.ArrangeAsync(api, clientEmail: email);
        using var admin = await api.CreateClientAsync("hq.admin");
        var template = await admin.PostJson("/api/informing/templates", new TemplateRequest(
            $"Обзор {TestJson.Unique(6)}", "Договор {{contract.number}} заключён", "Договор {{contract.number}} заключён.")).Read<TemplateDto>();
        var subscription = await admin.PostJson("/api/informing/subscriptions", Subscription(
            "Обзор", InformingEvent.ContractConcluded, template.Id, setup.ProductId)).Read<SubscriptionDto>();
        var contract = await ConcludeAsync(setup);
        await Eventually.Async(
            () => admin.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}"),
            p => p.Items.Any(l => l.Status == LetterStatus.Sent));

        // I0: the letter is in the period and under its subscription.
        var overview = await admin.GetJson<OverviewDto>("/api/informing/overview?days=7");
        Assert.Equal(7, overview.Days);
        Assert.Equal(7, overview.ByDay.Count);
        Assert.True(overview.Delivered >= 1);
        Assert.Equal(1, Assert.Single(overview.Subscriptions, s => s.Id == subscription.Id).Delivered);

        // I1: the row counts the last 30 days; the switch turns the subscription off.
        var row = (await admin.GetJson<List<SubscriptionRow>>("/api/informing/subscriptions")).Single(s => s.Id == subscription.Id);
        Assert.Equal(1, row.SentLast30Days);
        (await admin.PostJson($"/api/informing/subscriptions/{subscription.Id}/enabled", new SubscriptionEnabledRequest(false))).EnsureSuccessStatusCode();
        Assert.False((await admin.GetJson<SubscriptionDto>($"/api/informing/subscriptions/{subscription.Id}")).Enabled);

        // I5: the period filter and the export.
        var today = api.Clock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Single((await admin.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}&from={today}&to={today}")).Items);
        Assert.Empty((await admin.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}&to=2000-01-01")).Items);
        var export = await admin.GetAsync($"/api/informing/letters/export?subscriptionId={subscription.Id}", TestContext.Current.CancellationToken);
        export.EnsureSuccessStatusCode();
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType?.MediaType);

        // I7 and I4: the signature goes under the text; the preview fills the tags from the contract.
        var settings = await admin.GetJson<SettingsDto>("/api/informing/settings");
        var request = new SettingsRequest(
            settings.BatchTimes, settings.TimeZone, settings.SkipDaysOff, settings.SenderName, settings.SenderAddress, settings.ReplyTo, settings.MaxAttempts,
            settings.RetryMinutes, settings.MaxAttachmentsMb, settings.RetentionMonths, settings.AwaitEmailDays, settings.Signature, settings.QuietFrom, settings.QuietTo);
        var wrong = await admin.PutJson("/api/informing/settings", request with { QuietFrom = "25:00", QuietTo = "08:00" });
        Assert.Contains("quietFrom", await Errors(wrong), StringComparison.Ordinal);
        (await admin.PutJson("/api/informing/settings", request with { Signature = "ООО «Тест Лизинг»" })).EnsureSuccessStatusCode();
        try
        {
            var preview = await admin.PostJson("/api/informing/templates/preview", new TemplatePreviewRequest(
                "Договор {{contract.number}}", "Здравствуйте, {{client.name}}! {{nope}}", InformingEvent.ContractConcluded, contract.Number)).Read<TemplatePreviewDto>();
            Assert.Equal($"Договор {contract.Number}", preview.Subject);
            Assert.StartsWith($"Здравствуйте, {setup.Client.DisplayName}!", preview.Body, StringComparison.Ordinal);
            Assert.EndsWith("ООО «Тест Лизинг»", preview.Body, StringComparison.Ordinal);
            Assert.Equal(["nope"], preview.Unknown);
            Assert.Equal(email, preview.Recipient);
        }
        finally
        {
            (await admin.PutJson("/api/informing/settings", request)).EnsureSuccessStatusCode();
        }
    }

    private static SubscriptionRequest Subscription(
        string name, InformingEvent @event, long templateId, long? productId, int offsetDays = 0, DeliveryMode mode = DeliveryMode.Urgent,
        IReadOnlyList<ConditionRow>? conditions = null, IReadOnlyList<AttachmentSpec>? attachments = null, bool enabled = true) =>
        new($"{name} {TestJson.Unique(6)}", @event, enabled, offsetDays, false, mode, productId is { } id ? [id] : [], conditions ?? [], null, templateId,
            attachments ?? [], null, null, 0);

    private async Task<ContractDto> ConcludeAsync(ApplicationCatalog setup)
    {
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        return await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
    }

    private static Task<Billing.Endpoints.AccountView> BillingTestsAccountAsync(HttpClient client, long contractId) => BillingTests.AccountAsync(client, contractId);

    private static async Task<FileDto> UploadAsync(HttpClient client, string name, byte[] content)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", name);
        return await (await client.PostAsync("/api/informing/files", form, TestContext.Current.CancellationToken)).Read<FileDto>();
    }

    private async Task<IReadOnlyList<JsonNode>> MailsToAsync(string email)
    {
        using var http = new HttpClient { BaseAddress = api.MailpitAddress };
        var found = await Eventually.Async(
            async () => JsonNode.Parse(await http.GetStringAsync($"api/v1/search?query=to:{Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken))!,
            r => r["messages"]!.AsArray().Count > 0);
        return [.. found["messages"]!.AsArray().Select(m => m!)];
    }

    private static async Task<string> Errors(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}
