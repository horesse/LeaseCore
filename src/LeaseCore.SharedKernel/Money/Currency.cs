namespace LeaseCore.SharedKernel.Money;

/// <summary>ISO 4217 alphabetic currency code (EUR, USD, BYN).</summary>
public readonly record struct Currency
{
    public static readonly Currency Byn = new("BYN");
    public static readonly Currency Eur = new("EUR");
    public static readonly Currency Usd = new("USD");

    public Currency(string code)
    {
        if (code is not { Length: 3 } || !code.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException($"'{code}' is not an ISO 4217 alphabetic code.", nameof(code));
        }

        Code = code;
    }

    public string Code { get; }

    public override string ToString() => Code;
}
