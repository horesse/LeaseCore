using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using Microsoft.EntityFrameworkCore;
using P = LeaseCore.SharedKernel.Security.Permissions;

namespace LeaseCore.Parties.Access;

/// <summary>
/// The roles every company starts with (design A5): an administrator edits or deletes them like any other, and a deleted
/// template is not seeded again (its code stays on the deleted role).
/// </summary>
public static class AccessRoleTemplates
{
    public const string DealManager = "deal-manager";
    public const string Compliance = "compliance";
    public const string Accountant = "accountant";
    public const string Head = "head";
    public const string Observer = "observer";
    public const string ProductOwner = "product-owner";
    public const string ReferenceAdmin = "reference-admin";
    public const string AccessAdmin = "access-admin";

    public static readonly IReadOnlyList<(string Code, string Name, string Description, string[] Permissions)> All =
    [
        (AccessRole.BaseCode, "Базовый доступ", "Есть у каждого сотрудника в его подразделении и ниже: видеть лиц, заявления, договоры и платежи.",
            [P.PartyRead, P.ApplicationRead, P.ContractRead, P.PaymentRead]),
        (DealManager, "Менеджер по сделкам", "Ведёт клиентов и сделки: заявления, решение по ним, договоры и их изменения.",
            [P.PartyWrite, P.PartyPii, P.ApplicationWrite, P.ApplicationApprove, P.ContractPrepare, P.ContractConclude, P.ContractRevise, P.ContractTerminate]),
        (Compliance, "Комплаенс-офицер", "Проверяет клиентов и партнёров, видит их персональные данные.",
            [P.PartyPii, P.PartyCheck, P.ApplicationRead, P.ContractRead]),
        (Accountant, "Бухгалтер", "Разносит платежи и сверяет расчёты по договорам.",
            [P.PartyRead, P.ContractRead, P.PaymentAllocate]),
        (Head, "Руководитель", "Видит всё в своих подразделениях, решает по заявлениям и запросам доступа.",
            [P.PartyPii, P.ApplicationApprove, P.ContractRead, P.PaymentRead, P.AccessApprove]),
        (Observer, "Наблюдатель", "Только просмотр: лица, заявления, договоры и платежи без персональных данных.",
            [P.PartyRead, P.ApplicationRead, P.ContractRead, P.PaymentRead]),
        (ProductOwner, "Владелец продуктов", "Ведёт продукты, типы имущества и письма клиентам.",
            [P.ProductWrite, P.InformingWrite]),
        (ReferenceAdmin, "Администратор НСИ", "Ведёт справочники, календарь, курсы и оргструктуру.",
            [P.ReferenceWrite, P.StructureWrite, P.InformingWrite]),
        (AccessAdmin, "Администратор доступа", "Учётные записи, роли и назначения, журнал изменений.",
            [P.AccessAdmin, P.AuditRead, P.AccessApprove]),
    ];

    /// <summary>Adds the templates the company has never had; returns the roles by code.</summary>
    public static async Task<Dictionary<string, AccessRole>> EnsureAsync(PartiesDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var existing = await db.AccessRoles.Where(r => r.Code != null).ToDictionaryAsync(r => r.Code!, ct);
        var names = await db.AccessRoles.Where(r => r.DeletedAt == null).Select(r => r.Name).ToListAsync(ct);
        foreach (var (code, name, description, permissions) in All.Where(t => !existing.ContainsKey(t.Code)))
        {
            // An administrator's own role may have taken the name.
            var free = names.Contains(name) ? $"{name} (шаблон)" : name;
            var role = AccessRole.Create(free, description, permissions, null, "Система", now, code);
            db.AccessRoles.Add(role);
            existing[code] = role;
        }

        await db.SaveChangesAsync(ct);
        return existing.Where(r => r.Value.DeletedAt is null).ToDictionary();
    }
}
