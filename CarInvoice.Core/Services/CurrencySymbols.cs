namespace CarInvoice.Core.Services;

/// <summary>
/// Single source of truth for the sign printed in front of invoice amounts.
/// USD → "$", PKR → "Rs", EUR → "€", ... Unknown codes fall back to the ISO code itself.
/// Only Latin / common currency glyphs are used so Times New Roman (the invoice font) renders them.
/// </summary>
public static class CurrencySymbols
{
    /// <summary>Trim + uppercase; empty falls back to USD (same rule as AppSettingsService).</summary>
    public static string Normalize(string? currency)
        => string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();

    /// <summary>Display symbol for a currency code ("$", "Rs", "€", "£", "¥", "AED", ...).</summary>
    public static string GetSymbol(string? currency) => Normalize(currency) switch
    {
        "USD" => "$",
        "PKR" => "Rs",
        "EUR" => "€",
        "GBP" => "£",
        "JPY" => "¥",
        "CNY" => "¥",
        "AUD" => "A$",
        "CAD" => "C$",
        "SGD" => "S$",
        "CHF" => "CHF",
        "AED" => "AED",
        "SAR" => "SAR",
        var other => other,
    };

    /// <summary>
    /// Text placed before the amount: the symbol, followed by a NON-BREAKING space when it ends in a letter
    /// ("$6,500", "€6,500", "Rs\u00A06,500", "AED\u00A06,500"). A plain trailing space would be trimmed by Word
    /// because the template run has no xml:space="preserve"; U+00A0 survives and renders in Times New Roman.
    /// </summary>
    public static string GetMoneyPrefix(string? currency)
    {
        var symbol = GetSymbol(currency);
        return char.IsLetter(symbol[^1]) ? symbol + "\u00A0" : symbol;
    }
}
