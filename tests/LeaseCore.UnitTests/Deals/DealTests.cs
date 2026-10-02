using LeaseCore.Deals;
using LeaseCore.Deals.Contracts;
using LeaseCore.Deals.Domain;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LeaseCore.UnitTests.Deals;

/// <summary>DEAL-1–DEAL-4: the deal saga's way and its clock, without the bus.</summary>
public sealed class DealTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly IOptions<DealsOptions> Options = Microsoft.Extensions.Options.Options.Create(new DealsOptions());
    private static readonly NullLogger<Deal> Log = NullLogger<Deal>.Instance;

    private static Deal Started()
    {
        var (deal, _) = Deal.Start(
            new OpenDeal(7, "З-2026-000007", DateOnly.FromDateTime(Now.Date), 1, "Агро", 3, "hq.minsk.minsk1", "m1", "Менеджер", null, Now), Options, Log);
        return deal;
    }

    private static Deal Submitted()
    {
        var deal = Started();
        deal.Handle(new DealSubmitted(7, 11, "ООО «Альфа»", 100_000m, "EUR", ClientComplianceStatus.Approved, "m1", "Менеджер", Now.AddHours(1)), Options, Log);
        return deal;
    }

    [Fact]
    public void Start_schedules_the_draft_reminder_and_timeout()
    {
        var (deal, messages) = Deal.Start(
            new OpenDeal(7, "З-2026-000007", DateOnly.FromDateTime(Now.Date), 1, "Агро", 3, "hq.minsk.minsk1", "m1", "Менеджер", 5, Now), Options, Log);

        Assert.Equal(DealStage.Draft, deal.Stage);
        Assert.Equal((Now.AddDays(7), Now.AddDays(30)), (deal.RemindAt!.Value, deal.DueAt!.Value));
        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Equal(1, Assert.IsType<Wolverine.DeliveryMessage<DealDeadline>>(m).Message.Generation));
        Assert.Contains("partner:5", deal.Audience);
        Assert.Contains("unit:hq.minsk", deal.Audience);
    }

    [Fact]
    public void Submission_notifies_the_deal_managers_but_not_its_author_and_restarts_the_clock()
    {
        var deal = Started();

        var messages = deal.Handle(new DealSubmitted(7, 11, "ООО «Альфа»", 100_000m, "EUR", null, "m1", "Менеджер", Now.AddHours(1)), Options, Log);

        var notify = Assert.Single(messages.OfType<Notify>());
        Assert.Equal((NotificationKind.ApplicationUnderReview, "m1", "hq.minsk.minsk1"), (notify.Kind, notify.ExceptUserId, notify.UnitPath));
        Assert.Contains("ООО «Альфа»", notify.Text, StringComparison.Ordinal);
        Assert.Equal((DealStage.Review, 2), (deal.Stage, deal.Generation));
        Assert.Equal(Now.AddHours(1).AddDays(10), deal.DueAt);
    }

    [Fact]
    public void Deadline_of_an_earlier_step_does_nothing()
    {
        var deal = Submitted();

        var messages = deal.Handle(new DealDeadline(7, 1, DeadlineKind.Timeout), Options, new At(Now.AddDays(30)), Log);

        Assert.Empty(messages);
        Assert.Equal(DealStage.Review, deal.Stage);
    }

    [Fact]
    public void Review_timeout_asks_origination_to_reject_only_while_still_under_review()
    {
        var deal = Submitted();

        var reminder = deal.Handle(new DealDeadline(7, deal.Generation, DeadlineKind.Reminder), Options, new At(Now.AddDays(3)), Log);
        var timeout = deal.Handle(new DealDeadline(7, deal.Generation, DeadlineKind.Timeout), Options, new At(Now.AddDays(11)), Log);

        Assert.Equal(NotificationKind.DealReminder, Assert.IsType<Notify>(Assert.Single(reminder)).Kind);
        Assert.True(deal.Stalled);
        var close = Assert.IsType<CloseApplication>(Assert.Single(timeout));
        Assert.Equal((ApplicationClosure.Reject, ApplicationState.UnderReview), (close.Closure, close.ExpectedStatus));

        // The deal waits for Origination to say it closed the application.
        Assert.Equal(DealStage.Review, deal.Stage);
        var closed = deal.Handle(new DealApplicationClosed(7, DealOutcome.Rejected, close.Reason, true, null, Now.AddDays(11)), Log);
        Assert.Equal((DealStage.Lost, DealOutcome.Rejected), (deal.Stage, deal.Outcome));
        Assert.Single(closed.OfType<DealLost>());
        Assert.Equal(NotificationKind.DealClosed, Assert.Single(closed.OfType<Notify>()).Kind);
    }

    [Fact]
    public void First_payment_wins_the_deal_and_later_messages_are_ignored()
    {
        var deal = Submitted();
        deal.Handle(new DealApproved(7, "Руководитель", Now.AddDays(1)), Options, Log);
        var contracted = deal.Handle(
            new DealContracted(7, 70, "AGRO-2026-000001", 120_000m, "EUR", new DateOnly(2026, 10, 5), 36_000m, "Менеджер", Now.AddDays(2)), Options, Log);

        Assert.Equal(DealStage.Contracted, deal.Stage);
        Assert.Equal(new DateTimeOffset(2026, 10, 9, 0, 0, 0, TimeSpan.Zero), deal.DueAt);
        Assert.Single(contracted);

        var won = deal.Handle(new DealPaymentReceived(7, 9, 36_000m, "EUR", new DateOnly(2026, 10, 5), Now.AddDays(4)), Log);
        Assert.Equal((DealStage.Won, DealOutcome.Won), (deal.Stage, deal.Outcome));
        Assert.Equal(70, Assert.IsType<DealWon>(Assert.Single(won)).ContractId);
        Assert.Empty(deal.Handle(new DealContractTerminated(7, new DateOnly(2026, 11, 1), Now.AddDays(30)), Log));
        Assert.Equal(DealStage.Won, deal.Stage);
    }

    [Fact]
    public void Compliance_rejection_is_reported_once()
    {
        var deal = Submitted();

        var first = deal.Handle(new DealComplianceDecided(7, ClientComplianceStatus.Rejected, Now.AddHours(2)));
        var again = deal.Handle(new DealComplianceDecided(7, ClientComplianceStatus.Rejected, Now.AddHours(3)));

        Assert.Equal(NotificationKind.DealReminder, Assert.IsType<Notify>(Assert.Single(first)).Kind);
        Assert.Empty(again);
        Assert.Equal(ClientComplianceStatus.Rejected, deal.Compliance);
    }

    [Theory]
    [InlineData(3 * 24 * 60, "3 дн.")]
    [InlineData(5 * 60, "5 ч")]
    [InlineData(0, "1 мин")]
    public void Wait_is_said_in_days_hours_or_minutes(int minutes, string expected) =>
        Assert.Equal(expected, Deal.Describe(TimeSpan.FromMinutes(minutes)));

    private sealed class At(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
