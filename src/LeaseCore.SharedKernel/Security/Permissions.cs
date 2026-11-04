namespace LeaseCore.SharedKernel.Security;

/// <summary>Where a permission may be held: in an org unit (and below it, or there only) or only in the whole company.</summary>
public enum PermissionScope
{
    Unit = 1,
    Company,
}

/// <summary>
/// One permission of the role constructor (ORG-17, design A6): <paramref name="Code"/> is what the API checks and the
/// relation of the authorization model (<c>party.write</c> → <c>party_write</c>). A permission with
/// <see cref="PermissionScope.Company"/> makes a role assignable only to the whole company. <paramref name="Implies"/>
/// is the reading permission a writing one brings with it: who changes contracts sees them.
/// </summary>
public sealed record Permission(string Code, string Group, string Label, string? Hint, PermissionScope Scope, string? Implies = null)
{
    /// <summary>The relation of the permission in OpenFGA: <c>party.write</c> → <c>party_write</c>.</summary>
    public string Relation => Code.Replace('.', '_');
}

/// <summary>
/// The permissions fixed in code (docs/authorization.md): a role is a named set of them that an administrator builds
/// (design A5, A6), an assignment gives a role to an employee in a unit or in the whole company until a date (A7, A8).
/// </summary>
public static class Permissions
{
    public const string PartyRead = "party.read";
    public const string PartyWrite = "party.write";
    public const string PartyPii = "party.pii";
    public const string PartyCheck = "party.check";
    public const string ApplicationRead = "application.read";
    public const string ApplicationWrite = "application.write";
    public const string ApplicationApprove = "application.approve";
    public const string ContractRead = "contract.read";
    public const string ContractPrepare = "contract.prepare";
    public const string ContractConclude = "contract.conclude";
    public const string ContractRevise = "contract.revise";
    public const string ContractTerminate = "contract.terminate";
    public const string PaymentRead = "payment.read";
    public const string PaymentAllocate = "payment.allocate";
    public const string ProductWrite = "product.write";
    public const string ReferenceWrite = "reference.write";
    public const string InformingWrite = "informing.write";
    public const string StructureWrite = "structure.write";
    public const string AccessApprove = "access.approve";
    public const string AccessAdmin = "access.admin";
    public const string AuditRead = "audit.read";

    public static readonly IReadOnlyList<Permission> All =
    [
        new(PartyRead, "Лица", "Просмотр лиц", "карточки, договоры лица", PermissionScope.Unit),
        new(PartyWrite, "Лица", "Создание и изменение лиц", "анкеты, реквизиты, контакты", PermissionScope.Unit, PartyRead),
        new(PartyPii, "Лица", "Персональные данные без маски", "паспорт, личный номер, телефон", PermissionScope.Unit, PartyRead),
        new(PartyCheck, "Лица", "Проверки лиц", "решение комплаенса по клиенту", PermissionScope.Unit, PartyRead),
        new(ApplicationRead, "Заявления", "Просмотр заявлений", "заявления и сделки", PermissionScope.Unit),
        new(ApplicationWrite, "Заявления", "Создание заявлений", "анкета, расчёт, передача на рассмотрение", PermissionScope.Unit, ApplicationRead),
        new(ApplicationApprove, "Заявления", "Одобрение заявлений", "одобрить или отклонить", PermissionScope.Unit, ApplicationRead),
        new(ContractRead, "Договоры", "Просмотр договоров", "договоры, графики, документы", PermissionScope.Unit),
        new(ContractPrepare, "Договоры", "Подготовка договора", "черновик, график, печать", PermissionScope.Unit, ContractRead),
        new(ContractConclude, "Договоры", "Заключение договора", "заключение и ввод в действие", PermissionScope.Unit, ContractRead),
        new(ContractRevise, "Договоры", "Изменение условий", "новая редакция договора", PermissionScope.Unit, ContractRead),
        new(ContractTerminate, "Договоры", "Расторжение", "выкуп, расторжение, завершение", PermissionScope.Unit, ContractRead),
        new(PaymentRead, "Платежи", "Просмотр платежей", "платежи, лицевые счета, акты сверки", PermissionScope.Unit),
        new(PaymentAllocate, "Платежи", "Разнесение платежей", "ввод, выписки, разнесение, сторно", PermissionScope.Unit, PaymentRead),
        new(ProductWrite, "Каталог и НСИ", "Продукты и шаблоны", "продукты, имущество, шаблоны документов", PermissionScope.Company),
        new(ReferenceWrite, "Каталог и НСИ", "Справочники, курсы, календарь", null, PermissionScope.Company),
        new(InformingWrite, "Каталог и НСИ", "Информирование клиентов", "подписки, шаблоны и настройки писем", PermissionScope.Company),
        new(StructureWrite, "Структура и доступ", "Оргструктура и сотрудники", "подразделения, приём, перевод, увольнение", PermissionScope.Company),
        new(AccessApprove, "Структура и доступ", "Решения по запросам доступа", "к подразделению и нижестоящим", PermissionScope.Unit),
        new(AccessAdmin, "Структура и доступ", "Учётные записи, роли, назначения", null, PermissionScope.Company),
        new(AuditRead, "Структура и доступ", "Журнал изменений", "все действия в компании", PermissionScope.Company),
    ];

    public static readonly IReadOnlyDictionary<string, Permission> ByCode = All.ToDictionary(p => p.Code, StringComparer.Ordinal);

    /// <summary>The reading permissions: each opens the records of one area in the units where it is held (ORG-4).</summary>
    public static readonly IReadOnlyList<string> Reads = [PartyRead, ApplicationRead, ContractRead, PaymentRead];

    /// <summary>
    /// <paramref name="codes"/> with what they imply, known codes only, in catalog order: what a role really holds.
    /// A pure function.
    /// </summary>
    public static IReadOnlyList<string> Closure(IEnumerable<string> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var set = codes.Where(ByCode.ContainsKey).ToHashSet(StringComparer.Ordinal);
        foreach (var code in set.ToArray())
        {
            if (ByCode[code].Implies is { } implied)
            {
                set.Add(implied);
            }
        }

        return All.Where(p => set.Contains(p.Code)).Select(p => p.Code).ToArray();
    }

    /// <summary>Any of <paramref name="codes"/> is held only in the whole company, so the role is assigned only there.</summary>
    public static bool CompanyOnly(IEnumerable<string> codes) =>
        codes.Any(c => ByCode.TryGetValue(c, out var p) && p.Scope == PermissionScope.Company);
}
