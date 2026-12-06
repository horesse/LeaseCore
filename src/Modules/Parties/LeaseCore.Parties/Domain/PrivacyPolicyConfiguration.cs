using System.Text.Json.Serialization;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

public sealed record PrivacyPolicyContent(
    string Edition, DateOnly? EffectiveOn, string OperatorName, string OperatorAddress, string OperatorContact,
    string LegalBases, string Retention, string Recipients, string Transfers)
{
    public static PrivacyPolicyContent Empty { get; } = new("", null, "", "", "", "", "", "", "");

    public bool IsOperationalOn(DateOnly today) =>
        EffectiveOn is { } effective && effective <= today && !IsDemo
        && new[] { Edition, OperatorName, OperatorAddress, OperatorContact, LegalBases, Retention, Recipients, Transfers }
            .All(value => !string.IsNullOrWhiteSpace(value));

    [JsonIgnore]
    public bool IsDemo => (Edition ?? "").EndsWith("-demo", StringComparison.OrdinalIgnoreCase)
        || (OperatorContact ?? "").Contains("leasecore.invalid", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Draft and publication are stored together so editing a draft cannot change the public document.</summary>
public sealed class PrivacyPolicyConfiguration
{
    public const long SingletonId = 1;

    private PrivacyPolicyConfiguration()
    {
    }

    public long Id { get; private set; }
    public int Revision { get; private set; }
    public PrivacyPolicyContent? Draft { get; private set; }
    public PrivacyPolicyContent? Published { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    public void SaveDraft(int expectedRevision, PrivacyPolicyContent draft)
    {
        EnsureRevision(expectedRevision);
        Draft = draft with
        {
            Edition = draft.Edition?.Trim() ?? "",
            OperatorName = draft.OperatorName?.Trim() ?? "",
            OperatorAddress = draft.OperatorAddress?.Trim() ?? "",
            OperatorContact = draft.OperatorContact?.Trim() ?? "",
            LegalBases = draft.LegalBases?.Trim() ?? "",
            Retention = draft.Retention?.Trim() ?? "",
            Recipients = draft.Recipients?.Trim() ?? "",
            Transfers = draft.Transfers?.Trim() ?? "",
        };
        Revision++;
    }

    public void Publish(int expectedRevision, DateTimeOffset now, DateOnly? productionDate = null)
    {
        EnsureRevision(expectedRevision);
        if (Draft is not { EffectiveOn: not null } draft ||
            new[] { draft.Edition, draft.OperatorName, draft.OperatorAddress, draft.OperatorContact,
                draft.LegalBases, draft.Retention, draft.Recipients, draft.Transfers }.Any(string.IsNullOrWhiteSpace))
        {
            throw new DomainException("Для публикации заполните все поля, включая редакцию и дату вступления в силу.");
        }

        if (productionDate is { } today && !draft.IsOperationalOn(today))
        {
            throw new DomainException("Для рабочего стенда опубликуйте действующую политику с реквизитами оператора.");
        }

        if (draft != Published)
        {
            Published = draft;
            PublishedAt = now;
            Revision++;
        }
    }

    private void EnsureRevision(int expectedRevision)
    {
        if (Revision != expectedRevision)
        {
            throw new ConflictException("Настройки политики изменились. Обновите страницу и проверьте актуальный черновик.");
        }
    }
}
