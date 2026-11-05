using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// A role of the constructor (design A5, A6, ORG-17): a named set of permissions fixed in code (<see cref="Permissions"/>).
/// An administrator creates, edits and deletes roles; an edit holds for everyone with the role at once. A role with a
/// company permission is assigned only to the whole company. The system role «Базовый доступ» belongs to every employee
/// in their own unit without an assignment; it can be edited, not deleted. The audit journal keeps every version.
/// </summary>
public sealed class AccessRole
{
    /// <summary>The template code of the system role.</summary>
    public const string BaseCode = "base";

    private AccessRole()
    {
    }

    public long Id { get; private set; }

    /// <summary>A template the role was seeded from (<c>base</c>, <c>deal-manager</c>…); <c>null</c> for one an administrator made.</summary>
    public string? Code { get; private set; }

    public string Name { get; private set; } = null!;

    public string Description { get; private set; } = string.Empty;

    /// <summary>Permission codes with what they imply, in catalog order (<see cref="Permissions.Closure"/>).</summary>
    public List<string> Permissions { get; private set; } = [];

    public bool IsSystem => Code == BaseCode;

    /// <summary>Holds a permission of the whole company only: it is assigned only to the whole company.</summary>
    public bool CompanyOnly => SharedKernel.Security.Permissions.CompanyOnly(Permissions);

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public string? ChangedBy { get; private set; }

    public string? ChangedByName { get; private set; }

    /// <summary>Deleted: hidden from the constructor; the closed assignments keep pointing at it.</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public static AccessRole Create(string name, string? description, IEnumerable<string> permissions, string? by, string? byName, DateTimeOffset now, string? code = null)
    {
        var role = new AccessRole { Code = code, CreatedAt = now };
        role.Change(name, description, permissions, by, byName, now);
        return role;
    }

    /// <summary>Renames the role and replaces its permissions; the holders get the new set at once.</summary>
    public void Change(string name, string? description, IEnumerable<string> permissions, string? by, string? byName, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Укажите название роли.");
        }

        var codes = permissions.ToList();
        if (codes.FirstOrDefault(c => !SharedKernel.Security.Permissions.ByCode.ContainsKey(c)) is { } unknown)
        {
            throw new DomainException($"Неизвестное разрешение «{unknown}».");
        }

        var held = SharedKernel.Security.Permissions.Closure(codes);
        if (held.Count == 0)
        {
            throw new DomainException("В роли должно быть хотя бы одно разрешение.");
        }

        if (IsSystem && SharedKernel.Security.Permissions.CompanyOnly(held))
        {
            throw new DomainException("«Базовый доступ» действует в подразделении сотрудника: разрешения всей компании в него не входят.");
        }

        SeparationOfDuties.Ensure(held);
        Name = name.Trim();
        Description = description?.Trim() ?? string.Empty;
        Permissions = [.. held];
        ChangedAt = now;
        ChangedBy = by;
        ChangedByName = byName;
    }

    /// <summary>Deletes the role; <paramref name="openAssignments"/> of it must be closed first.</summary>
    public void Delete(int openAssignments, string? by, string? byName, DateTimeOffset now)
    {
        if (IsSystem)
        {
            throw new DomainException("«Базовый доступ» удалить нельзя: его разрешения есть у каждого сотрудника.");
        }

        if (openAssignments > 0)
        {
            throw new ConflictException($"Роль назначена ({openAssignments}): сначала закройте назначения.");
        }

        DeletedAt = now;
        ChangedAt = now;
        ChangedBy = by;
        ChangedByName = byName;
    }

    /// <summary>ORG-21 for roles (design A6): permissions one person must not hold together in one role.</summary>
    public static class SeparationOfDuties
    {
        /// <summary>Pairs that no role may hold both of, with why.</summary>
        public static readonly IReadOnlyList<(string A, string B, string Why)> Conflicts =
        [
            (SharedKernel.Security.Permissions.PartyCheck, SharedKernel.Security.Permissions.ApplicationWrite,
                "Решение комплаенса и создание заявления в одной роли нельзя: проверяющий не готовит сделку."),
            (SharedKernel.Security.Permissions.PaymentAllocate, SharedKernel.Security.Permissions.ContractConclude,
                "Разнесение платежей и заключение договоров в одной роли нельзя: деньги учитывает не тот, кто заключает."),
        ];

        public static void Ensure(IReadOnlyCollection<string> permissions)
        {
            ArgumentNullException.ThrowIfNull(permissions);
            if (Conflicts.FirstOrDefault(c => permissions.Contains(c.A) && permissions.Contains(c.B)) is { Why: { } why })
            {
                throw new DomainException(why);
            }
        }
    }
}
