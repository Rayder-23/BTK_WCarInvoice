using System.Globalization;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>Converts Japanese era dates (令和 / 平成 / 昭和) to Western calendar strings.</summary>
public static partial class JapaneseEraConverter
{
    private static readonly Dictionary<string, int> EraStartYear = new(StringComparer.Ordinal)
    {
        ["令和"] = 2018, // Reiwa 1 = 2019 → offset = startYear + eraYear
        ["平成"] = 1988, // Heisei 1 = 1989
        ["昭和"] = 1925, // Showa 1 = 1926
    };

    /// <summary>
    /// Formats full dates as dd/MM/yyyy and year-month as MM/yyyy (matching English ECJ samples).
    /// </summary>
    public static string Convert(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var t = text.Trim()
            .Replace('／', '/')
            .Replace('年', '年')
            .Replace('　', ' ');

        // Already Western: 07/08/2026 or 03/2015 or 2026-08-07
        if (LooksWestern(t))
            return NormalizeWestern(t);

        var full = EraFullDateRegex().Match(t);
        if (full.Success)
        {
            var year = ToGregorianYear(full.Groups["era"].Value, int.Parse(full.Groups["y"].Value, CultureInfo.InvariantCulture));
            var month = int.Parse(full.Groups["m"].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(full.Groups["d"].Value, CultureInfo.InvariantCulture);
            return $"{day:00}/{month:00}/{year}";
        }

        var ym = EraYearMonthRegex().Match(t);
        if (ym.Success)
        {
            var year = ToGregorianYear(ym.Groups["era"].Value, int.Parse(ym.Groups["y"].Value, CultureInfo.InvariantCulture));
            var month = int.Parse(ym.Groups["m"].Value, CultureInfo.InvariantCulture);
            return $"{month:00}/{year}";
        }

        var yearOnly = EraYearOnlyRegex().Match(t);
        if (yearOnly.Success)
        {
            var year = ToGregorianYear(yearOnly.Groups["era"].Value, int.Parse(yearOnly.Groups["y"].Value, CultureInfo.InvariantCulture));
            return year.ToString(CultureInfo.InvariantCulture);
        }

        // Numeric JP: 2026年8月7日
        var westernJp = WesternJpFullRegex().Match(t);
        if (westernJp.Success)
        {
            var year = int.Parse(westernJp.Groups["y"].Value, CultureInfo.InvariantCulture);
            var month = int.Parse(westernJp.Groups["m"].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(westernJp.Groups["d"].Value, CultureInfo.InvariantCulture);
            return $"{day:00}/{month:00}/{year}";
        }

        var westernYm = WesternJpYmRegex().Match(t);
        if (westernYm.Success)
        {
            var year = int.Parse(westernYm.Groups["y"].Value, CultureInfo.InvariantCulture);
            var month = int.Parse(westernYm.Groups["m"].Value, CultureInfo.InvariantCulture);
            return $"{month:00}/{year}";
        }

        return t;
    }

    public static int ToGregorianYear(string era, int eraYear)
    {
        if (!EraStartYear.TryGetValue(era, out var baseYear))
            return eraYear;
        return baseYear + eraYear;
    }

    private static bool LooksWestern(string t)
        => WesternSlashFullRegex().IsMatch(t)
           || WesternSlashYmRegex().IsMatch(t)
           || WesternIsoRegex().IsMatch(t);

    private static string NormalizeWestern(string t)
    {
        var iso = WesternIsoRegex().Match(t);
        if (iso.Success)
        {
            var year = int.Parse(iso.Groups["y"].Value, CultureInfo.InvariantCulture);
            var month = int.Parse(iso.Groups["m"].Value, CultureInfo.InvariantCulture);
            var day = int.Parse(iso.Groups["d"].Value, CultureInfo.InvariantCulture);
            return $"{day:00}/{month:00}/{year}";
        }

        var full = WesternSlashFullRegex().Match(t);
        if (full.Success)
        {
            var a = int.Parse(full.Groups["a"].Value, CultureInfo.InvariantCulture);
            var b = int.Parse(full.Groups["b"].Value, CultureInfo.InvariantCulture);
            var y = int.Parse(full.Groups["y"].Value, CultureInfo.InvariantCulture);
            // Prefer dd/MM/yyyy when first part > 12; else assume already dd/MM or MM/dd from sample (dd/MM).
            if (a > 12)
                return $"{a:00}/{b:00}/{y}";
            // Samples use dd/MM/yyyy
            return $"{a:00}/{b:00}/{y}";
        }

        var ym = WesternSlashYmRegex().Match(t);
        if (ym.Success)
        {
            var m = int.Parse(ym.Groups["m"].Value, CultureInfo.InvariantCulture);
            var y = int.Parse(ym.Groups["y"].Value, CultureInfo.InvariantCulture);
            return $"{m:00}/{y}";
        }

        return t;
    }

    [GeneratedRegex(@"^(?<era>令和|平成|昭和)\s*(?<y>\d{1,2})\s*年\s*(?<m>\d{1,2})\s*月\s*(?<d>\d{1,2})\s*日?", RegexOptions.Compiled)]
    private static partial Regex EraFullDateRegex();

    [GeneratedRegex(@"^(?<era>令和|平成|昭和)\s*(?<y>\d{1,2})\s*年\s*(?<m>\d{1,2})\s*月", RegexOptions.Compiled)]
    private static partial Regex EraYearMonthRegex();

    [GeneratedRegex(@"^(?<era>令和|平成|昭和)\s*(?<y>\d{1,2})\s*年\s*$", RegexOptions.Compiled)]
    private static partial Regex EraYearOnlyRegex();

    [GeneratedRegex(@"^(?<y>\d{4})\s*年\s*(?<m>\d{1,2})\s*月\s*(?<d>\d{1,2})\s*日?", RegexOptions.Compiled)]
    private static partial Regex WesternJpFullRegex();

    [GeneratedRegex(@"^(?<y>\d{4})\s*年\s*(?<m>\d{1,2})\s*月", RegexOptions.Compiled)]
    private static partial Regex WesternJpYmRegex();

    [GeneratedRegex(@"^(?<a>\d{1,2})/(?<b>\d{1,2})/(?<y>\d{4})$", RegexOptions.Compiled)]
    private static partial Regex WesternSlashFullRegex();

    [GeneratedRegex(@"^(?<m>\d{1,2})/(?<y>\d{4})$", RegexOptions.Compiled)]
    private static partial Regex WesternSlashYmRegex();

    [GeneratedRegex(@"^(?<y>\d{4})-(?<m>\d{1,2})-(?<d>\d{1,2})$", RegexOptions.Compiled)]
    private static partial Regex WesternIsoRegex();
}
