using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Products.Domain;

/// <summary>A leasing product (PRD-1). Its parameters, form and rules live in <see cref="ProductVersion"/>.</summary>
public sealed partial class Product
{
    private Product()
    {
    }

    public long Id { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public static Product Create(string code, string name) => new()
    {
        Code = CodePattern().IsMatch(code ?? string.Empty)
            ? code!
            : throw new DomainException("Код продукта: латинские строчные буквы, цифры и «_», начинается с буквы, до 64 символов."),
        Name = ValidateName(name),
    };

    public void Rename(string name) => Name = ValidateName(name);

    private static string ValidateName(string name) =>
        string.IsNullOrWhiteSpace(name) ? throw new DomainException("Название продукта обязательно.") : name.Trim();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}$")]
    private static partial Regex CodePattern();
}
