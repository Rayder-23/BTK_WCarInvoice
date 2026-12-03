using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Kawazu;

namespace CarInvoice.Core.Services;

/// <summary>
/// Offline Japanese → romaji helper (Kawazu + bundled IPADIC via NMeCab), producing simplified
/// Hepburn without macrons (とうおん → toon, こうた → kota) as used on English ECJ certificates.
/// </summary>
public static partial class EcjRomaji
{
    private static readonly object Gate = new();
    private static readonly Lazy<KawazuConverter?> Converter = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    public static bool IsAvailable => Converter.Value is not null;

    /// <summary>Romanizes Japanese text; returns simplified lower-case romaji (input unchanged when unavailable).</summary>
    public static string ToRomaji(string text, bool spaced = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var conv = Converter.Value;
        string raw;
        if (conv is null)
        {
            raw = text;
        }
        else
        {
            try
            {
                lock (Gate)
                {
                    // Task.Run: never block on a captured UI SynchronizationContext.
                    raw = Task.Run(() => conv.Convert(text, To.Romaji, spaced ? Mode.Spaced : Mode.Normal, RomajiSystem.Hepburn))
                        .GetAwaiter().GetResult();
                }
            }
            catch
            {
                raw = text;
            }
        }
        return Simplify(raw);
    }

    /// <summary>Strips macrons/apostrophes and collapses long vowels (ou/oo → o, uu → u).</summary>
    public static string Simplify(string romaji)
    {
        if (string.IsNullOrEmpty(romaji)) return string.Empty;
        var decomposed = romaji.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch is '\'' or '’' or '^') continue;
            sb.Append(ch);
        }
        var s = sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
        s = s.Replace("ou", "o", StringComparison.Ordinal)
             .Replace("oo", "o", StringComparison.Ordinal)
             .Replace("uu", "u", StringComparison.Ordinal);
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>Title-cases each space/hyphen separated word.</summary>
    public static string Title(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        return WordRegex().Replace(s.Trim(), m => char.ToUpperInvariant(m.Value[0]) + m.Value[1..].ToLowerInvariant());
    }

    private static KawazuConverter? Create()
    {
        try
        {
            var dic = ResolveIpaDicPath();
            return string.IsNullOrEmpty(dic) ? new KawazuConverter() : new KawazuConverter(dic);
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveIpaDicPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "IpaDic"),
            Path.Combine(AppContext.BaseDirectory, "content", "IpaDic"),
        };
        foreach (var c in candidates)
            if (File.Exists(Path.Combine(c, "char.bin")))
                return c;
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "char.bin")))
            return AppContext.BaseDirectory;
        return null;
    }

    [GeneratedRegex(@"[A-Za-z]+")]
    private static partial Regex WordRegex();
}
