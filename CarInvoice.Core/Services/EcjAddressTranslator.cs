using System.Text;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>
/// Converts Japanese big-to-small addresses into English small-to-big form, preserving the full
/// administrative hierarchy: 都道府県 → 市/郡 → 区 → 町/村 → town (字) → block numbers.
/// e.g. 大阪府大阪市住之江区南港北1-14-16 → 1-14-16 Nankokita, Suminoe-ku, Osaka-shi, Osaka.
/// Each segment is romanized via the bundled place tables first, then Kawazu (offline).
/// </summary>
public static partial class EcjAddressTranslator
{
    private static readonly Dictionary<char, string> AdminSuffix = new()
    {
        ['市'] = "-shi", ['区'] = "-ku", ['郡'] = "-gun", ['町'] = "-cho", ['村'] = "-mura",
    };

    public static string ToEnglish(string? japanese)
    {
        if (string.IsNullOrWhiteSpace(japanese)) return string.Empty;
        var raw = EcjFieldValidator.Clean(japanese);
        if (raw == "***") return "***";

        var code = string.Empty;
        var codeMatch = CodeRegex().Match(raw);
        if (codeMatch.Success)
        {
            code = " " + codeMatch.Value.Trim();
            raw = raw[..codeMatch.Index].Trim();
        }

        if (!EcjFieldValidator.ContainsCjk(raw))
            return (raw + code).Trim();

        var rest = NormalizeNumbers(raw.Replace(" ", ""));

        // 1) Prefecture
        string? pref = null;
        foreach (var (jp, en) in Prefectures())
        {
            if (rest.StartsWith(jp, StringComparison.Ordinal))
            {
                pref = en;
                rest = rest[jp.Length..];
                break;
            }
        }
        if (pref is null)
        {
            var pm = Regex.Match(rest, @"^(?<n>[^\d\-]{2,3}?)(?<s>都|道|府|県)");
            if (pm.Success)
            {
                var guess = Prefectures().FirstOrDefault(p => p.Jp.Length == pm.Value.Length && EcjFormLayout.Levenshtein(p.Jp, pm.Value) == 1);
                pref = guess.En ?? Segment(pm.Groups["n"].Value);
                rest = rest[pm.Length..];
            }
        }

        // 2) 市 / 区 / 郡 levels (repeatable: 大阪市住之江区, ○○郡○○町)
        var admin = new List<string>();
        while (true)
        {
            var m = Regex.Match(rest, @"^(?<n>[^\d\-]+?)(?<s>[市区郡])");
            if (!m.Success) break;
            var name = m.Groups["n"].Value;
            var len = m.Length;
            // 四日市市 / 廿日市市: the 市 belongs to the name when another 市 follows immediately.
            if (m.Groups["s"].Value == "市" && len < rest.Length && rest[len] == '市')
            {
                name += "市";
                len++;
            }
            admin.Add(Segment(name) + AdminSuffix[m.Groups["s"].Value[0]]);
            rest = rest[len..];
        }

        // 3) 町 / 村 level (only when the name has ≥ 2 characters: 大塚町 → Otsuka-cho, but 元町 stays a town name)
        string? cho = null;
        var cm = Regex.Match(rest, @"^(?<n>[^\d\-]{2,}?)(?<s>[町村])(?=[\d\-]|$)");
        if (cm.Success)
        {
            cho = Segment(cm.Groups["n"].Value) + AdminSuffix[cm.Groups["s"].Value[0]];
            rest = rest[cm.Length..];
        }

        // 4) Town (字/丁) name + block numbers + anything after (building etc.)
        var tm = Regex.Match(rest, @"^(?<town>[^\d\-]*)(?<num>[\d][\d\-]*)?(?<tail>.*)$");
        var town = tm.Groups["town"].Value;
        var num = tm.Groups["num"].Value.Trim('-');
        var tail = tm.Groups["tail"].Value.Trim('-', ' ');

        var first = new List<string>();
        if (num.Length > 0) first.Add(num);
        if (town.Length > 0) first.Add(Segment(town));
        // 大塚町381-1 → "381-1 Otsuka-cho" (number belongs to the 町 when no 字/town name follows).
        if (cho is not null)
        {
            if (town.Length == 0) first.Add(cho);
            else admin.Add(cho);
        }
        if (tail.Length > 0) first.Add(EcjFieldValidator.ContainsCjk(tail) ? Segment(tail) : tail);

        var parts = new List<string>();
        if (first.Count > 0) parts.Add(string.Join(' ', first));
        parts.AddRange(Enumerable.Reverse(admin));
        if (!string.IsNullOrWhiteSpace(pref)) parts.Add(pref!);

        var result = string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return (result + code).Trim();
    }

    /// <summary>Romanizes one address segment: place tables first, Kawazu fallback.</summary>
    public static string Segment(string jp)
    {
        if (string.IsNullOrWhiteSpace(jp)) return string.Empty;
        jp = jp.Trim();
        if (EcjCodeTables.Places.TryGetValue(jp, out var en)) return en;
        if (EcjCodeTables.PlateOffices.TryGetValue(jp, out en)) return en;
        if (EcjCodeTables.Localities.TryGetValue(jp, out en)) return en;
        if (!EcjFieldValidator.ContainsCjk(jp)) return jp;
        // 条 (Hokkaido grid addresses): 北1条西 → Kita 1-jo Nishi
        var romaji = EcjRomaji.ToRomaji(jp).Replace(" ", "", StringComparison.Ordinal);
        return EcjRomaji.Title(romaji);
    }

    private static List<(string Jp, string En)> Prefectures()
        => EcjCodeTables.Terms
            .Where(t => t.Japanese.EndsWith('県') || t.Japanese.EndsWith('府') || t.Japanese == "北海道" || t.Japanese == "東京都")
            .OrderByDescending(t => t.Japanese.Length)
            .Select(t => (t.Japanese, t.English))
            .ToList();

    private static string NormalizeNumbers(string s)
    {
        s = s.Replace("丁目", "-", StringComparison.Ordinal)
             .Replace("番地", "-", StringComparison.Ordinal)
             .Replace("番", "-", StringComparison.Ordinal)
             .Replace("号", "", StringComparison.Ordinal)
             .Replace("条", "-jo ", StringComparison.Ordinal);
        // Long-vowel mark / 一 misread as a hyphen only between digits (keeps 一宮 etc.).
        s = Regex.Replace(s, @"(?<=\d)[ー一](?=\d)", "-");
        // の between digits: 1の2 → 1-2
        s = Regex.Replace(s, @"(?<=\d)の(?=\d)", "-");
        s = Regex.Replace(s, @"-{2,}", "-");
        // A '-' or '一' misread between kanji (OCR) is not a number separator.
        s = Regex.Replace(s, @"(?<=[^\d\s])-(?=[^\d\s])", "");
        return s.Trim('-');
    }

    [GeneratedRegex(@"\[[0-9\s]+\]\s*$")]
    private static partial Regex CodeRegex();
}
