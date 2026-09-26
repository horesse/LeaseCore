using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Catalog.Domain;

/// <summary>
/// A kind of leased asset (CHR-2), e.g. «Транспорт» → «Легковой». A child inherits the characteristics of its
/// parent's published schema. The characteristics themselves live in <see cref="AssetSchemaVersion"/>.
/// </summary>
public sealed partial class AssetType
{
    private AssetType()
    {
    }

    public long Id { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public long? ParentId { get; private set; }

    public static AssetType Create(string code, string name, AssetType? parent) => new()
    {
        Code = CodePattern().IsMatch(code ?? string.Empty)
            ? code!
            : throw new DomainException("Код вида: латинские строчные буквы, цифры и «_», начинается с буквы, до 64 символов."),
        Name = ValidateName(name),
        ParentId = parent?.Id,
    };

    public void Rename(string name) => Name = ValidateName(name);

    private static string ValidateName(string name) =>
        string.IsNullOrWhiteSpace(name) ? throw new DomainException("Название вида обязательно.") : name.Trim();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}$")]
    private static partial Regex CodePattern();
}
