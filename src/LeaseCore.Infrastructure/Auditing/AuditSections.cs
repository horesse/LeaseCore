using System.Globalization;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>Design A10: the part of the system an entry of the journal is about, as the filter «Раздел» names it.</summary>
public enum AuditSection
{
    SignIn,
    Accounts,
    Roles,
    Access,
    Structure,
    Parties,
    Applications,
    Contracts,
    Payments,
    Products,
    Reference,
    Informing,
    Other,
}

/// <summary>
/// Design A10: an entry of the journal as a person reads it: its section, what was done («Договор изменён») and the
/// detail («№ 148 · Status: Draft → Active»). Pure functions of the entry; the values are the ones the caller may see.
/// </summary>
public static class AuditSections
{
    private enum Gender
    {
        Masculine,
        Feminine,
        Neuter,
    }

    private static readonly Dictionary<string, (AuditSection Section, string Noun, Gender Gender)> Entities = new(StringComparer.Ordinal)
    {
        ["auth.ActiveDirectory"] = (AuditSection.Accounts, "Интеграция Active Directory", Gender.Feminine),
        ["parties.AccessRole"] = (AuditSection.Roles, "Роль", Gender.Feminine),
        ["parties.AccessAssignment"] = (AuditSection.Access, "Назначение роли", Gender.Neuter),
        ["parties.UnitAccessRequest"] = (AuditSection.Access, "Запрос доступа", Gender.Masculine),
        ["parties.UnitAccessSettings"] = (AuditSection.Access, "Настройка запросов доступа", Gender.Feminine),
        ["parties.PrivacyPolicyConfiguration"] = (AuditSection.Access, "Политика обработки персональных данных", Gender.Feminine),
        ["parties.UnitAccessGrant"] = (AuditSection.Access, "Доступ к подразделению", Gender.Masculine),
        ["parties.EmployeeUnitRole"] = (AuditSection.Access, "Роль в подразделении", Gender.Feminine),
        ["parties.PartnerAccount"] = (AuditSection.Accounts, "Связь учётной записи партнёра", Gender.Feminine),
        ["parties.PendingAdministrator"] = (AuditSection.Accounts, "Первый администратор", Gender.Masculine),
        ["parties.Employee"] = (AuditSection.Structure, "Сотрудник", Gender.Masculine),
        ["parties.OrgUnit"] = (AuditSection.Structure, "Подразделение", Gender.Neuter),
        ["parties.EmployeeAssignment"] = (AuditSection.Structure, "Назначение сотрудника", Gender.Neuter),
        ["parties.UnitMove"] = (AuditSection.Structure, "Перенос подразделения", Gender.Masculine),
        ["parties.UnitPaymentSettings"] = (AuditSection.Structure, "Реквизиты подразделения", Gender.Feminine),
        ["parties.Party"] = (AuditSection.Parties, "Лицо", Gender.Neuter),
        ["parties.PartyFile"] = (AuditSection.Parties, "Файл лица", Gender.Masculine),
        ["parties.OrgEmployee"] = (AuditSection.Parties, "Представитель организации", Gender.Masculine),
        ["parties.ComplianceDecision"] = (AuditSection.Parties, "Решение проверки", Gender.Neuter),
        ["origination.Application"] = (AuditSection.Applications, "Заявление", Gender.Neuter),
        ["origination.ApplicationFile"] = (AuditSection.Applications, "Файл заявления", Gender.Masculine),
        ["deals.Deal"] = (AuditSection.Applications, "Сделка", Gender.Feminine),
        ["contracts.Contract"] = (AuditSection.Contracts, "Договор", Gender.Masculine),
        ["contracts.Revision"] = (AuditSection.Contracts, "Редакция договора", Gender.Feminine),
        ["contracts.RevisionDraft"] = (AuditSection.Contracts, "Черновик допсоглашения", Gender.Masculine),
        ["contracts.PrintedDocument"] = (AuditSection.Contracts, "Печатный документ", Gender.Masculine),
        ["billing.Payment"] = (AuditSection.Payments, "Платёж", Gender.Masculine),
        ["billing.Allocation"] = (AuditSection.Payments, "Разнесение", Gender.Neuter),
        ["billing.Refund"] = (AuditSection.Payments, "Возврат", Gender.Masculine),
        ["billing.Charge"] = (AuditSection.Payments, "Начисление", Gender.Neuter),
        ["billing.Account"] = (AuditSection.Payments, "Лицевой счёт", Gender.Masculine),
        ["products.Product"] = (AuditSection.Products, "Продукт", Gender.Masculine),
        ["products.ProductVersion"] = (AuditSection.Products, "Версия продукта", Gender.Feminine),
        ["products.DocumentTemplate"] = (AuditSection.Products, "Шаблон документа", Gender.Masculine),
        ["catalog.AssetType"] = (AuditSection.Products, "Вид имущества", Gender.Masculine),
        ["catalog.AssetSchemaVersion"] = (AuditSection.Products, "Версия схемы вида", Gender.Feminine),
        ["catalog.CharacteristicDefinition"] = (AuditSection.Products, "Характеристика", Gender.Feminine),
        ["reference.ExchangeRate"] = (AuditSection.Reference, "Курс валюты", Gender.Masculine),
        ["reference.CalendarDay"] = (AuditSection.Reference, "День календаря", Gender.Masculine),
        ["reference.DictionaryEntry"] = (AuditSection.Reference, "Значение справочника", Gender.Neuter),
        ["reference.ReferenceDictionary"] = (AuditSection.Reference, "Справочник", Gender.Masculine),
        ["reference.RateIndex"] = (AuditSection.Reference, "Индекс ставки", Gender.Masculine),
        ["reference.RateIndexValue"] = (AuditSection.Reference, "Значение индекса", Gender.Neuter),
        ["informing.Subscription"] = (AuditSection.Informing, "Подписка", Gender.Feminine),
        ["informing.Template"] = (AuditSection.Informing, "Шаблон письма", Gender.Masculine),
        ["informing.Letter"] = (AuditSection.Informing, "Письмо", Gender.Neuter),
        ["informing.InformingSettings"] = (AuditSection.Informing, "Настройки информирования", Gender.Feminine),
    };

    /// <summary>A whole module that falls into one section when its entity is not listed.</summary>
    private static readonly Dictionary<string, AuditSection> Schemas = new(StringComparer.Ordinal)
    {
        ["parties"] = AuditSection.Parties,
        ["origination"] = AuditSection.Applications,
        ["deals"] = AuditSection.Applications,
        ["contracts"] = AuditSection.Contracts,
        ["billing"] = AuditSection.Payments,
        ["products"] = AuditSection.Products,
        ["catalog"] = AuditSection.Products,
        ["reference"] = AuditSection.Reference,
        ["informing"] = AuditSection.Informing,
    };

    public static AuditSection SectionOf(string entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity switch
        {
            AccountJournal.SignIn => AuditSection.SignIn,
            AccountJournal.AccountAction => AuditSection.Accounts,
            _ when Entities.TryGetValue(entity, out var known) => known.Section,
            _ => Schemas.GetValueOrDefault(entity.Split('.')[0], AuditSection.Other),
        };
    }

    /// <summary>
    /// What a filter by <paramref name="section"/> compares: the entities named for it, the schemas that fall into it
    /// whole and the entities of those schemas that belong elsewhere.
    /// </summary>
    public static (string[] Entities, string[] Schemas, string[] Except) FilterOf(AuditSection section)
    {
        string[] named = section switch
        {
            AuditSection.SignIn => [AccountJournal.SignIn],
            AuditSection.Accounts => [AccountJournal.AccountAction, .. Named(section)],
            _ => Named(section),
        };
        string[] schemas = [.. Schemas.Where(s => s.Value == section).Select(s => s.Key)];
        string[] except = [.. Entities.Where(e => e.Value.Section != section && schemas.Contains(e.Key.Split('.')[0])).Select(e => e.Key)];
        return (named, schemas, except);
    }

    /// <summary>«Договор изменён», «Вход в систему», «Учётная запись заблокирована», the name of an event.</summary>
    public static string What(string entity, AuditAction action, IReadOnlyList<AuditChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (entity == AccountJournal.SignIn)
        {
            return "Вход в систему";
        }

        if (entity == AccountJournal.AccountAction)
        {
            return changes.FirstOrDefault(c => c.Field != AccountJournal.LoginField)?.Field is { } done
                ? $"Учётная запись: {done.ToLower(CultureInfo.GetCultureInfo("ru-RU"))}"
                : "Учётная запись";
        }

        var (noun, gender) = Entities.TryGetValue(entity, out var known) ? (known.Noun, known.Gender) : (entity, Gender.Masculine);
        if (action == AuditAction.Recorded)
        {
            return changes.FirstOrDefault(c => c.Field == EventSourcing.EventStoreAudit.EventField)?.New is { } name ? $"{noun}: {name}" : noun;
        }

        var verb = (action, gender) switch
        {
            (AuditAction.Added, Gender.Masculine) => "создан",
            (AuditAction.Added, Gender.Feminine) => "создана",
            (AuditAction.Added, _) => "создано",
            (AuditAction.Deleted, Gender.Masculine) => "удалён",
            (AuditAction.Deleted, Gender.Feminine) => "удалена",
            (AuditAction.Deleted, _) => "удалено",
            (_, Gender.Masculine) => "изменён",
            (_, Gender.Feminine) => "изменена",
            _ => "изменено",
        };
        return $"{noun} {verb}";
    }

    /// <summary>«№ 148 · Status: Draft → Active · Rate: 9 → 8.75»: the record and up to three of its changes.</summary>
    public static string Detail(string entity, long? entityId, IReadOnlyList<AuditChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (entity == AccountJournal.SignIn)
        {
            return string.Join(" · ", changes.Where(c => c.Field is "Browser" or "Login").Select(c => c.New).OfType<string>());
        }

        if (entity == AccountJournal.AccountAction)
        {
            var login = changes.FirstOrDefault(c => c.Field == AccountJournal.LoginField)?.New;
            var detail = changes.FirstOrDefault(c => c.Field != AccountJournal.LoginField)?.New;
            return string.Join(" — ", new[] { login, detail }.Where(v => !string.IsNullOrEmpty(v)));
        }

        var shown = changes.Where(c => c.Field != EventSourcing.EventStoreAudit.EventField).Take(3).Select(Show);
        var parts = entityId is { } id ? shown.Prepend($"№ {id.ToString(CultureInfo.InvariantCulture)}") : shown;
        var text = string.Join(" · ", parts);
        return changes.Count(c => c.Field != EventSourcing.EventStoreAudit.EventField) > 3 ? text + " …" : text;
    }

    private static string[] Named(AuditSection section) => [.. Entities.Where(e => e.Value.Section == section).Select(e => e.Key)];

    private static string Show(AuditChange change) => change switch
    {
        { Opaque: true } => $"{change.Field}: изменено",
        { Old: null, New: null } => change.Field,
        { Old: null } => $"{change.Field}: {change.New}",
        { New: null } => $"{change.Field}: {change.Old} → —",
        _ => $"{change.Field}: {change.Old} → {change.New}",
    };
}
