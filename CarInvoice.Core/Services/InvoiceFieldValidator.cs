using System.Net.Mail;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>Per-field checks run before an invoice is generated. Each returns null when the value is fine.</summary>
public static class InvoiceFieldValidator
{
    public const decimal MaxPrice = 100_000_000m;

    // JDM frame codes: VR2E26, ZRR80, KSP130, DBA-ZRR80 ...
    private static readonly Regex ChassisCodePattern = new(@"^(?=.*[A-Z])[A-Z0-9]+(?:-[A-Z0-9]+)*$", RegexOptions.Compiled);
    // Serial part (123481, 03223377) or a full 17-character VIN.
    private static readonly Regex ChassisNumberPattern = new(@"^[A-Z0-9]+(?:-[A-Z0-9]+)*$", RegexOptions.Compiled);

    public static string? ValidateChassisCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "Chassis Code is required.";
        var c = code.Trim().ToUpperInvariant();
        if (c.Length is < 2 or > 15 || !ChassisCodePattern.IsMatch(c))
            return "Chassis Code should look like VR2E26 or ZRR80 (letters and digits, 2–15 characters).";
        return null;
    }

    public static string? ValidateChassisNumber(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return "Chassis Number is required.";
        var n = number.Trim().ToUpperInvariant();
        var length = n.Replace("-", string.Empty).Length;
        if (length is < 3 or > 17 || !ChassisNumberPattern.IsMatch(n))
            return "Chassis Number should be the serial (e.g. 123481) or a 17-character VIN — letters, digits and '-' only.";
        return null;
    }

    public static string? ValidatePrice(decimal price)
    {
        if (price <= 0) return "Price must be more than 0.";
        if (price >= MaxPrice) return "Price looks too large — check for an extra digit.";
        return null;
    }

    /// <summary>Email is optional; when present it must be a single plain address.</summary>
    public static string? ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var e = email.Trim();
        try
        {
            var parsed = new MailAddress(e);
            var at = e.LastIndexOf('@');
            if (parsed.Address == e && at > 0 && e.IndexOf('.', at) > at + 1 && !e.EndsWith('.') && !e.Contains(' '))
                return null;
        }
        catch (FormatException)
        {
        }
        return $"Customer email \"{e}\" is not a valid address.";
    }
}
