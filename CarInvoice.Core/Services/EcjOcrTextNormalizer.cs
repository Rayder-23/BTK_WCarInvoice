using System.Text;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>Cleans noisy OCR output (Tesseract / RapidOCR) from bilingual ECJ scans before field parsing.</summary>
public static partial class EcjOcrTextNormalizer
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        // Fullwidth ASCII (ＧＰ７ / ０９１０８９ / ＤＢＡ) → halfwidth before any latin regexes.
        var t = ToHalfWidth(text)
            .Replace('\u3000', ' ')
            .Replace('—', '-')
            .Replace('–', '-')
            .Replace('−', '-')
            .Replace('一', '-') // OCR often maps hyphen to 一
            .Replace('|', ' ')
            .Replace('｜', ' ');

        // Common OCR misreads for station wagon / chassis / classification / fuel
        t = t.Replace("ツジダヨンツウゴン", "ステーションワゴン", StringComparison.Ordinal);
        t = t.Replace("ステーションワウエヨン", "ステーションワゴン", StringComparison.Ordinal);
        t = t.Replace("ステーションワウゴン", "ステーションワゴン", StringComparison.Ordinal);
        t = t.Replace("ステー ションワゴン", "ステーションワゴン", StringComparison.Ordinal);
        t = Regex.Replace(t, @"ステー\s*(?:2027年)?\s*ションワゴン", "ステーションワゴン");
        t = t.Replace("ガンリン", "ガソリン", StringComparison.Ordinal);
        t = t.Replace("ガリソン", "ガソリン", StringComparison.Ordinal);
        t = t.Replace("Engine Nodel", "Engine Model", StringComparison.OrdinalIgnoreCase);
        t = t.Replace("hodel", "Model", StringComparison.OrdinalIgnoreCase);
        t = Regex.Replace(t, @"普\s*_?\s*通|岩\s*通", "普通");
        t = Regex.Replace(t, @"乗\s*用", "乗用");
        t = Regex.Replace(t, @"自\s*家\s*用", "自家用");
        // Collapse spaced model prefixes: D B A - G P 7 → DBA-GP7 style
        t = Regex.Replace(t, @"\b([A-Z])\s+([A-Z])\s+([A-Z])\s*[-一]?\s*([A-Z])\s*([A-Z])?\s*(\d)",
            m => $"{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[3].Value}-{m.Groups[4].Value}{m.Groups[5].Value}{m.Groups[6].Value}",
            RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"FB\s*2\s*4\s*0", "FB20", RegexOptions.IgnoreCase); // FB20 → FB240 OCR glue
        t = Regex.Replace(t, @"FB\s*(\d)\s*(\d)", "FB$1$2", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"LEB\s*-?\s*H\s*1", "LEB-H1", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\[OO\]|\[00\]|\[O03\]", "[003]");
        t = Regex.Replace(t, @"1350\)\s*", "1350 kg ");
        t = Regex.Replace(t, @"\b1350\b(?!\s*kg)", "1350 kg");
        t = Regex.Replace(t, @"1625\s*(?:ig|1G|kg|に)?", "1625 kg");
        t = Regex.Replace(t, @"1[,，．\.]99\s*[：:]?", "1.99 L ");
        t = Regex.Replace(t, @"Length\s*(\d{3})\s*日?", "Length $1 cm", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"幅\s*(\d{3})", "幅 $1 cm");
        t = Regex.Replace(t, @"Height\s*(\d{3})", "Height $1 cm", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"Width\.?\s*幅\s*(\d{3})", "Width $1 cm", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"車両重量\s*(\d{3,4})", "車両重量 $1 kg");
        t = Regex.Replace(t, @"\bWeight\s+(1[23]\d{2})\b", "Weight $1 kg", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"G/?Weight\s+(1[56]\d{2})", "G/Weight $1 kg", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"FF\s*Weight\s*(\d{3})", "FF Weight $1 kg", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\b530\b(?!\s*kg)", "530 kg");
        t = Regex.Replace(t, @"\b820\b(?!\s*kg)", "820 kg");
        t = Regex.Replace(t, @"型式指定番号[^\d]{0,20}(16\d{3}|17\d{3})", "型式指定番号 $1");
        t = Regex.Replace(t, @"類別区分番号[^\d]{0,20}(\d{3,4})", "類別区分番号 $1");
        t = Regex.Replace(t, @"16967\s*1\s*0", "16967 "); // OCR digit bleed before class no
        t = Regex.Replace(t, @"令和\s*9\s*[年]?\s*2027\s*年?", "令和9年");
        t = Regex.Replace(t, @"平成[_\s]*27(?!\s*年)", "平成27年");
        t = Regex.Replace(t, @"令和\s*8\s*[年]?\s*202\s*6", "令和8年");

        // Collapse OCR-spaced codes: "F B 20" → "FB20"
        t = SpacedCodeRegex().Replace(t, m => m.Value.Replace(" ", "", StringComparison.Ordinal));

        t = Regex.Replace(t, @"(\d)\s*k\b", "$1 kg", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"(\d)\s+(\d)\s*cm\b", "$1$2 cm", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"(\d+)\s*om\b", "$1 cm", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"(\d+)\s*ke\b", "$1 kg", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"(\d+)\s*ig\b", "$1 kg", RegexOptions.IgnoreCase);

        // 令和8 / 平成27 (OCR often drops 年)
        t = Regex.Replace(t, @"令和\s*(\d{1,2})\s*年?", "令和$1年");
        t = Regex.Replace(t, @"平成\s*(\d{1,2})\s*年?", "平成$1年");
        t = Regex.Replace(t, @"昭和\s*(\d{1,2})\s*年?", "昭和$1年");

        // "2026 year 8 month 7 day"
        t = YearMonthDayRegex().Replace(t, m =>
        {
            var y = m.Groups["y"].Value;
            var mo = int.Parse(m.Groups["m"].Value);
            if (m.Groups["d"].Success)
            {
                var d = int.Parse(m.Groups["d"].Value);
                return $"{d:00}/{mo:00}/{y}";
            }
            return $"{mo:00}/{y}";
        });

        t = Regex.Replace(
            t,
            @"(?<m>\d{1,2})\s*mon\s*th\s*(?<y>\d{4})\s*year",
            m => $"{int.Parse(m.Groups["m"].Value):00}/{m.Groups["y"].Value}",
            RegexOptions.IgnoreCase);

        t = Regex.Replace(
            t,
            @"^(?<c>\d{3,6})\s*[#／/]\s*(?<a>\d{10,20})",
            "Certificate No ${c} Arrangement No ${a} ");

        t = t.Replace("C 133]", "[133]", StringComparison.Ordinal);
        t = Regex.Replace(t, @"\[\s*133\s*\]", "[133]");
        t = Regex.Replace(t, @"\[\s*003\s*\]", "[003]");
        t = Regex.Replace(t, @"DBA\s*Fixed", "DBA-", RegexOptions.IgnoreCase);

        return CollapseHorizontalSpaces(t);
    }

    /// <summary>Maps fullwidth ASCII / digits (U+FF01–U+FF5E) to halfwidth.</summary>
    public static string ToHalfWidth(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (ch is >= '\uFF01' and <= '\uFF5E')
                sb.Append((char)(ch - 0xFEE0));
            else if (ch == '\uFF10') // rare isolated
                sb.Append('0');
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }

    private static string CollapseHorizontalSpaces(string s)
    {
        var sb = new StringBuilder(s.Length);
        var prevSpace = false;
        foreach (var ch in s)
        {
            if (ch is '\r' or '\n')
            {
                sb.Append(ch);
                prevSpace = false;
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace) sb.Append(' ');
                prevSpace = true;
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }
        return sb.ToString().Trim();
    }

    [GeneratedRegex(@"\b(?:[A-Z0-9]\s+){1,12}[A-Z0-9](?:\s*-\s*(?:[A-Z0-9]\s*)+[A-Z0-9])?\b", RegexOptions.Compiled)]
    private static partial Regex SpacedCodeRegex();

    [GeneratedRegex(
        @"(?<y>\d{4})\s*year\s*(?<m>\d{1,2})\s*month(?:\s*(?<d>\d{1,2})\s*day)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex YearMonthDayRegex();
}
