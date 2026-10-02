using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Informing;

/// <summary>INF-5: a letter skipped for want of an e-mail waits for one; other skipped letters stay as they are.</summary>
public sealed class LetterResendTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 2, 9, 0, 0, TimeSpan.Zero);

    private static Letter Letter()
    {
        var subscription = Subscription.Create(
            new SubscriptionDraft("Договор заключён", InformingEvent.ContractConcluded, true, 0, false, DeliveryMode.Urgent, [], [], null, 1, [], null, null), null, Now);
        return LeaseCore.Informing.Domain.Letter.Queue(
            subscription, "concluded:1", 0, new LetterContract(1, "Д-1", 7, "Альфа", 3, "1"), new DateOnly(2026, 10, 1), new Dictionary<string, string>(), Now, TimeZoneInfo.Utc, Now);
    }

    [Fact]
    public void Letter_with_no_email_waits_and_goes_again_when_the_client_gets_one()
    {
        var letter = Letter();
        letter.SkipForNoEmail(Now);
        Assert.Equal((LetterStatus.Skipped, true), (letter.Status, letter.AwaitingEmail));

        var later = Now.AddHours(5);
        letter.EmailAppeared(later);

        Assert.Equal((LetterStatus.Queued, false, later, (string?)null), (letter.Status, letter.AwaitingEmail, letter.SendAt, letter.Reason));
        Assert.False(letter.IsComposed);
    }

    [Fact]
    public void Letter_skipped_by_its_condition_is_not_sent_when_an_email_appears_nor_by_hand()
    {
        var letter = Letter();
        letter.Skip("условие не выполнено", Now);

        letter.EmailAppeared(Now);

        Assert.Equal(LetterStatus.Skipped, letter.Status);
        Assert.Throws<DomainException>(() => letter.Resend("Администратор", Now));
    }

    [Fact]
    public void Letter_with_no_email_can_be_sent_again_by_hand()
    {
        var letter = Letter();
        letter.SkipForNoEmail(Now);

        letter.Resend("Администратор", Now);

        Assert.Equal((LetterStatus.Queued, false), (letter.Status, letter.AwaitingEmail));
        Assert.EndsWith("Отправка повторена: Администратор", letter.History[^1].Text, StringComparison.Ordinal);
    }
}
