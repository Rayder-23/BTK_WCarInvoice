using System.Text;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>Romanizes Japanese vehicle registration plate strings for ECJ output.</summary>
public static partial class EcjPlateRomanizer
{
    private static readonly Dictionary<char, string> Hiragana = new()
    {
        ['あ'] = "A", ['い'] = "I", ['う'] = "U", ['え'] = "E", ['お'] = "O",
        ['か'] = "Ka", ['き'] = "Ki", ['く'] = "Ku", ['け'] = "Ke", ['こ'] = "Ko",
        ['さ'] = "Sa", ['し'] = "Shi", ['す'] = "Su", ['せ'] = "Se", ['そ'] = "So",
        ['た'] = "Ta", ['ち'] = "Chi", ['つ'] = "Tsu", ['て'] = "Te", ['と'] = "To",
        ['な'] = "Na", ['に'] = "Ni", ['ぬ'] = "Nu", ['ね'] = "Ne", ['の'] = "No",
        ['は'] = "Ha", ['ひ'] = "Hi", ['ふ'] = "Fu", ['へ'] = "He", ['ほ'] = "Ho",
        ['ま'] = "Ma", ['み'] = "Mi", ['む'] = "Mu", ['め'] = "Me", ['も'] = "Mo",
        ['や'] = "Ya", ['ゆ'] = "Yu", ['よ'] = "Yo",
        ['ら'] = "Ra", ['り'] = "Ri", ['る'] = "Ru", ['れ'] = "Re", ['ろ'] = "Ro",
        ['わ'] = "Wa", ['を'] = "Wo", ['ん'] = "N",
        ['が'] = "Ga", ['ぎ'] = "Gi", ['ぐ'] = "Gu", ['げ'] = "Ge", ['ご'] = "Go",
        ['ざ'] = "Za", ['じ'] = "Ji", ['ず'] = "Zu", ['ぜ'] = "Ze", ['ぞ'] = "Zo",
        ['だ'] = "Da", ['ぢ'] = "Ji", ['づ'] = "Zu", ['で'] = "De", ['ど'] = "Do",
        ['ば'] = "Ba", ['び'] = "Bi", ['ぶ'] = "Bu", ['べ'] = "Be", ['ぼ'] = "Bo",
        ['ぱ'] = "Pa", ['ぴ'] = "Pi", ['ぷ'] = "Pu", ['ぺ'] = "Pe", ['ぽ'] = "Po",
    };

    public static string Romanize(string? plate)
    {
        if (string.IsNullOrWhiteSpace(plate))
            return string.Empty;

        var check = EcjFieldValidator.Validate("RegistrationNo", plate);
        var t = check.Value.Length > 0 ? check.Value : EcjFieldValidator.Clean(plate);
        var m = PlateRegex().Match(t);
        if (m.Success)
        {
            var locality = RomanizeLocality(m.Groups["loc"].Value);
            var cls = m.Groups["cls"].Value;
            var kana = RomanizeKana(m.Groups["kana"].Value);
            var num = m.Groups["num"].Value;
            return $"{locality} {cls} {kana} {num}".Trim();
        }

        // Unstructured fallback: romanize each space-separated token as a whole word
        // (なにわ → Naniwa, not Na-Ni-Wa).
        var tokens = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(tok => EcjFieldValidator.ContainsCjk(tok)
                ? (tok.Length == 1 && Hiragana.ContainsKey(tok[0]) ? RomanizeKana(tok) : RomanizeLocality(tok))
                : tok);
        return CollapseSpaces(string.Join(' ', tokens));
    }

    public static string RomanizeLocality(string jp)
    {
        if (string.IsNullOrWhiteSpace(jp)) return string.Empty;
        if (EcjCodeTables.PlateOffices.TryGetValue(jp, out var en)) return en;
        if (EcjCodeTables.Localities.TryGetValue(jp, out en)) return en;
        if (!EcjFieldValidator.ContainsCjk(jp)) return jp;
        return EcjRomaji.Title(EcjRomaji.ToRomaji(jp).Replace(" ", "", StringComparison.Ordinal));
    }

    private static string RomanizeKana(string kana)
    {
        if (kana.Length == 1 && Hiragana.TryGetValue(kana[0], out var rom))
            return rom;
        return EcjRomaji.Title(EcjRomaji.ToRomaji(kana));
    }

    private static string CollapseSpaces(string s)
        => SpaceRegex().Replace(s, " ").Trim();

    [GeneratedRegex(@"^(?<loc>[\u3040-\u30FF\u4E00-\u9FFF]+)\s*(?<cls>\d{1,3}[A-Z]{0,2})\s*(?<kana>[\u3040-\u309Fー])\s*(?<num>\d{1,4})$", RegexOptions.Compiled)]
    private static partial Regex PlateRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex SpaceRegex();
}
