using System.Net;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Payments;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Origination.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// CMN-4: in-app notifications go to the roles that act on them, in the unit of the record and above it (ORG-6), and
/// not to whoever caused them. Seeded tree: hq → minsk → minsk1, hq → gomel → gomel1.
/// </summary>
public sealed class NotificationTests(ApiFixture api)
{
    [Fact]
    public async Task Submitted_application_notifies_the_deal_managers_above_it_but_not_its_author_or_another_branch()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var author = await api.CreateClientAsync("minsk1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        var created = await author.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        (await author.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        var title = $"Заявление № {created.Number} на рассмотрении";

        var mine = await Eventually.Async(() => SettledAsync(region), p => p.Items.Any(n => n.Title == title));
        var notification = mine.Items.Single(n => n.Title == title);

        Assert.Equal((NotificationKind.ApplicationUnderReview, $"/applications/{created.Id}", false), (notification.Kind, notification.Link, notification.Read));
        Assert.Contains(setup.Client.DisplayName, notification.Text, StringComparison.Ordinal);
        Assert.DoesNotContain((await ListAsync(author)).Items, n => n.Title == title);
        Assert.DoesNotContain((await ListAsync(gomel)).Items, n => n.Title == title);
        Assert.DoesNotContain((await ListAsync(accountant)).Items, n => n.Title == title);

        // Read by the region head only; somebody else's notification is not there to mark.
        var foreign = await gomel.PostAsync($"/api/notifications/{notification.Id}/read", null, TestContext.Current.CancellationToken);
        (await region.PostAsync($"/api/notifications/{notification.Id}/read", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var after = await SettledAsync(region);

        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.True(after.Items.Single(n => n.Id == notification.Id).Read);
        // Tests run in parallel: an application submitted meanwhile adds an unread notification of its own.
        var arrived = after.Items.Count(n => !n.Read && mine.Items.All(m => m.Id != n.Id));
        Assert.Equal(mine.Unread - 1 + arrived, after.Unread);
    }

    internal static Task<NotificationsPage> ListAsync(HttpClient client) => client.GetJson<NotificationsPage>("/api/notifications");

    /// <summary>
    /// The inbox counts the unread and lists the page in two queries, so a notification that arrives in between (tests run in
    /// parallel and events arrive through Kafka after the request) is in one and not the other. Two reads that agree are a consistent page.
    /// </summary>
    private static async Task<NotificationsPage> SettledAsync(HttpClient client)
    {
        var page = await ListAsync(client);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var again = await ListAsync(client);
            if (again.Unread == page.Unread && again.Items.Select(n => (n.Id, n.Read)).SequenceEqual(page.Items.Select(n => (n.Id, n.Read))))
            {
                return again;
            }

            page = again;
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        return page;
    }
}

/// <summary>CMN-4: the overdue notification needs the days to pass, so it runs with the clock scenarios.</summary>
[Collection(nameof(ClockCollection))]
public sealed class OverdueNotificationTests(ApiFixture api)
{
    [Fact]
    public async Task Account_going_overdue_notifies_managers_and_accountants_once()
    {
        var billing = new BillingTests(api);
        var (contract, setup) = await billing.ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var advance = (await BillingTests.AccountAsync(accountant, contract.Id)).Charges.Single(c => c.Kind == ChargeKind.Advance);

        // Three days after the advance fell due nothing is paid; two small payments run the ledger twice.
        var day = advance.DueDate.AddDays(3);
        api.Clock.MoveTo(day);
        await billing.SetRateAsync(day);
        foreach (var amount in new[] { 10m, 20m })
        {
            (await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, day, amount, "BYN", setup.Client.DisplayName, null, null, null)))
                .EnsureSuccessStatusCode();
        }

        var title = $"Просрочка по договору № {contract.Number}";
        var toManager = await Eventually.Async(() => NotificationTests.ListAsync(manager), p => p.Items.Any(n => n.Title == title));
        var toAccountant = await Eventually.Async(() => NotificationTests.ListAsync(accountant), p => p.Items.Any(n => n.Title == title));
        var notification = Assert.Single(toManager.Items, n => n.Title == title);

        Assert.Equal((NotificationKind.Overdue, $"/contracts/{contract.Id}?tab=payments"), (notification.Kind, notification.Link));
        Assert.Contains($"{setup.Client.DisplayName}: ", notification.Text, StringComparison.Ordinal);
        Assert.Contains(" EUR с ", notification.Text, StringComparison.Ordinal);
        Assert.Single(toAccountant.Items, n => n.Title == title);
        Assert.DoesNotContain((await NotificationTests.ListAsync(gomel)).Items, n => n.Title == title);

        (await accountant.PostAsync("/api/notifications/read", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.Equal(0, (await NotificationTests.ListAsync(accountant)).Unread);
    }
}
