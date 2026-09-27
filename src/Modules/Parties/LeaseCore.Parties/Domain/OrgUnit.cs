using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// Node of the org tree (ORG-1). The root is the head organization (tenant). <see cref="Path"/> is the
/// ltree of unit codes from the root, e.g. <c>hq.minsk.minsk1</c>, and is what visibility compares against.
/// </summary>
public sealed partial class OrgUnit
{
    private OrgUnit()
    {
    }

    public long Id { get; private set; }

    public long? ParentId { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public LTree Path { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    public int Depth => Path.ToString().Split('.').Length;

    public static OrgUnit CreateRoot(string code, string name, DateOnly validFrom) =>
        new() { Code = ValidateCode(code), Name = ValidateName(name), Path = new LTree(code), ValidFrom = validFrom };

    public OrgUnit CreateChild(string code, string name, DateOnly validFrom)
    {
        if (!IsActiveOn(validFrom))
        {
            throw new DomainException($"Родительское подразделение «{Name}» не действует на {validFrom:dd.MM.yyyy}.");
        }

        return new OrgUnit
        {
            ParentId = Id,
            Code = ValidateCode(code),
            Name = ValidateName(name),
            Path = new LTree($"{Path}.{code}"),
            ValidFrom = validFrom,
        };
    }

    public bool IsActiveOn(DateOnly date) => ValidFrom <= date && (ValidTo is null || date < ValidTo);

    public void Rename(string name) => Name = ValidateName(name);

    /// <summary>
    /// ORG-11: moves the unit under <paramref name="parent"/>; its path changes, and the caller moves the paths of
    /// the units below it with <see cref="Rebase"/>. A unit cannot go under itself or its own subtree.
    /// </summary>
    public void MoveUnder(OrgUnit parent, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (ParentId is null)
        {
            throw new DomainException("Головную организацию перенести нельзя.");
        }

        if (parent.Id == Id || parent.Path.ToString().StartsWith($"{Path}.", StringComparison.Ordinal))
        {
            throw new DomainException($"Подразделение «{Name}» нельзя перенести в само себя или в дочернее.");
        }

        if (parent.Id == ParentId)
        {
            throw new DomainException($"Подразделение «{Name}» уже входит в «{parent.Name}».");
        }

        if (!parent.IsActiveOn(today))
        {
            throw new DomainException($"Подразделение «{parent.Name}» не действует на {today:dd.MM.yyyy}.");
        }

        ParentId = parent.Id;
        Path = new LTree($"{parent.Path}.{Code}");
    }

    /// <summary>ORG-11: a unit below a moved one follows it.</summary>
    internal void Rebase(string from, string to) => Path = new LTree(UnitPaths.Rebase(Path.ToString(), from, to));

    public void Close(DateOnly validTo)
    {
        if (validTo <= ValidFrom)
        {
            throw new DomainException("Дата закрытия должна быть позже даты открытия.");
        }

        ValidTo = validTo;
    }

    /// <summary>A code becomes an ltree label: latin lowercase, digits and underscore.</summary>
    public static string ValidateCode(string code) => CodePattern().IsMatch(code)
        ? code
        : throw new DomainException("Код подразделения: латинские строчные буквы, цифры и «_», начинается с буквы, до 64 символов.");

    private static string ValidateName(string name) => string.IsNullOrWhiteSpace(name)
        ? throw new DomainException("Название подразделения обязательно.")
        : name.Trim();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}$")]
    private static partial Regex CodePattern();
}
