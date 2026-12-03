using System.Text;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>
/// Offline owner/user name romanizer.
/// Companies: legal form moved to a trailing English suffix and the body built from glossary
/// tokens (ホンダ→Honda, カーズ→Cars, 三重→Mie …) with Kawazu only for unknown runs.
/// Persons: each space-separated token romanized separately (高柳 紀香 → Takayanagi Norika); always NeedsReview.
/// </summary>
public sealed partial class EcjNameRomanizer : IDisposable
{
    public Task<(string Romanized, bool NeedsReview)> RomanizePersonOrCompanyAsync(string? text, CancellationToken ct = default)
        => Task.FromResult(Romanize(text));

    public static (string Romanized, bool NeedsReview) Romanize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (string.Empty, false);
        var t = EcjFieldValidator.Clean(text);
        if (t == "***") return ("***", false);

        var rule = EcjCodeTables.CompanySuffixRules
            .OrderByDescending(r => r.Prefix.Length)
            .FirstOrDefault(r => t.Contains(r.Prefix, StringComparison.Ordinal));
        if (rule is not null)
        {
            var body = t.Replace(rule.Prefix, " ", StringComparison.Ordinal).Trim(' ', '・', '-');
            var fixedBody = FixConfusables(body);
            var en = RomanizeCompanyBody(fixedBody, out var fuzzy);
            var unknown = EcjFieldValidator.ContainsCjk(en) || string.IsNullOrWhiteSpace(en);
            return (unknown ? t : $"{en} {rule.EnglishSuffix}".Trim(), unknown || fuzzy || UsedKawazu(fixedBody));
        }

        if (!EcjFieldValidator.ContainsCjk(t))
            return (t, LooksLikePersonalName(t));

        return (RomanizePerson(t), true);
    }

    /// <summary>
    /// Typical given-name readings (first character / following characters). MeCab's IPAdic reads
    /// name kanji with dictionary words (幸太 → saiwai futoshi); names use these name readings (幸太 → Kota).
    /// Results are always flagged NeedsReview.
    /// </summary>
    private static readonly Dictionary<char, string> GivenFirst = new() { ['幸'] = "ko", ['康'] = "ko", ['光'] = "ko", ['浩'] = "hiro", ['宏'] = "hiro", ['弘'] = "hiro", ['博'] = "hiro", ['裕'] = "yu", ['優'] = "yu", ['悠'] = "yu", ['勇'] = "yu", ['由'] = "yu", ['結'] = "yu", ['祐'] = "yu", ['雄'] = "yu", ['健'] = "ken", ['賢'] = "ken", ['謙'] = "ken", ['憲'] = "ken", ['研'] = "ken", ['翔'] = "sho", ['将'] = "sho", ['正'] = "masa", ['雅'] = "masa", ['昌'] = "masa", ['真'] = "ma", ['麻'] = "ma", ['和'] = "kazu", ['一'] = "ichi", ['大'] = "dai", ['拓'] = "taku", ['卓'] = "taku", ['隆'] = "taka", ['孝'] = "taka", ['貴'] = "taka", ['高'] = "taka", ['達'] = "tatsu", ['竜'] = "ryu", ['龍'] = "ryu", ['亮'] = "ryo", ['良'] = "ryo", ['涼'] = "ryo", ['遼'] = "ryo", ['陽'] = "yo", ['洋'] = "yo", ['信'] = "nobu", ['伸'] = "nobu", ['秀'] = "hide", ['英'] = "hide", ['智'] = "tomo", ['知'] = "tomo", ['朋'] = "tomo", ['友'] = "tomo", ['直'] = "nao", ['尚'] = "nao", ['美'] = "mi", ['未'] = "mi", ['愛'] = "ai", ['彩'] = "aya", ['綾'] = "aya", ['明'] = "aki", ['昭'] = "aki", ['晃'] = "aki", ['章'] = "aki", ['秋'] = "aki", ['克'] = "katsu", ['勝'] = "katsu", ['純'] = "jun", ['順'] = "jun", ['淳'] = "jun", ['潤'] = "jun", ['俊'] = "shun", ['駿'] = "shun", ['春'] = "haru", ['晴'] = "haru", ['遥'] = "haru", ['千'] = "chi", ['早'] = "sa", ['沙'] = "sa", ['紗'] = "sa", ['咲'] = "saki", ['七'] = "nana", ['清'] = "kiyo", ['聖'] = "sei", ['誠'] = "sei", ['文'] = "fumi", ['典'] = "nori", ['則'] = "nori", ['紀'] = "nori", ['恵'] = "megu", ['久'] = "hisa", ['義'] = "yoshi", ['佳'] = "yoshi", ['芳'] = "yoshi", ['善'] = "yoshi", ['政'] = "masa", ['修'] = "shu", ['周'] = "shu", ['恭'] = "kyo", ['京'] = "kyo", ['啓'] = "kei", ['圭'] = "kei", ['慶'] = "kei", ['敬'] = "kei", ['輝'] = "teru", ['照'] = "teru", ['剛'] = "tsuyo", ['武'] = "take", ['竹'] = "take", ['豊'] = "toyo", ['富'] = "tomi", ['寛'] = "hiro", ['広'] = "hiro", ['太'] = "ta", ['奈'] = "na", ['菜'] = "na", ['那'] = "na", ['里'] = "ri", ['理'] = "ri", ['莉'] = "ri", ['香'] = "ka", ['花'] = "ka", ['華'] = "ka", ['加'] = "ka", ['夏'] = "na", ['希'] = "ki", ['樹'] = "ju", ['舞'] = "mai", ['芽'] = "me", ['萌'] = "moe", ['桃'] = "momo", ['百'] = "mo", ['茂'] = "shige", ['重'] = "shige", ['成'] = "nari", ['也'] = "ya", ['哉'] = "ya", ['斗'] = "to", ['人'] = "hito", ['志'] = "shi", ['史'] = "fumi", ['勉'] = "tsutomu", ['進'] = "shin", ['新'] = "shin", ['慎'] = "shin", ['心'] = "shin", ['晋'] = "shin", ['紳'] = "shin" };
    private static readonly Dictionary<char, string> GivenRest = new() { ['太'] = "ta", ['郎'] = "ro", ['朗'] = "ro", ['子'] = "ko", ['美'] = "mi", ['香'] = "ka", ['花'] = "ka", ['華'] = "ka", ['佳'] = "ka", ['加'] = "ka", ['奈'] = "na", ['菜'] = "na", ['那'] = "na", ['恵'] = "e", ['江'] = "e", ['枝'] = "e", ['代'] = "yo", ['世'] = "yo", ['乃'] = "no", ['里'] = "ri", ['理'] = "ri", ['莉'] = "ri", ['梨'] = "ri", ['希'] = "ki", ['紀'] = "ki", ['樹'] = "ki", ['輝'] = "ki", ['貴'] = "ki", ['基'] = "ki", ['喜'] = "ki", ['介'] = "suke", ['輔'] = "suke", ['助'] = "suke", ['祐'] = "suke", ['雄'] = "o", ['男'] = "o", ['夫'] = "o", ['生'] = "o", ['央'] = "o", ['也'] = "ya", ['哉'] = "ya", ['弥'] = "ya", ['斗'] = "to", ['人'] = "to", ['登'] = "to", ['翔'] = "to", ['平'] = "hei", ['兵'] = "hei", ['吾'] = "go", ['悟'] = "go", ['剛'] = "go", ['健'] = "ken", ['賢'] = "ken", ['謙'] = "ken", ['一'] = "ichi", ['二'] = "ji", ['次'] = "ji", ['治'] = "ji", ['司'] = "ji", ['史'] = "shi", ['志'] = "shi", ['士'] = "shi", ['嗣'] = "shi", ['優'] = "yu", ['悠'] = "yu", ['裕'] = "yu", ['由'] = "yu", ['結'] = "yu", ['大'] = "dai", ['隆'] = "taka", ['孝'] = "taka", ['亮'] = "ryo", ['良'] = "ryo", ['涼'] = "ryo", ['陽'] = "yo", ['洋'] = "hiro", ['宏'] = "hiro", ['弘'] = "hiro", ['博'] = "hiro", ['浩'] = "hiro", ['信'] = "nobu", ['伸'] = "nobu", ['秀'] = "hide", ['英'] = "hide", ['智'] = "tomo", ['知'] = "tomo", ['朋'] = "tomo", ['友'] = "tomo", ['直'] = "nao", ['尚'] = "nao", ['実'] = "mi", ['未'] = "mi", ['愛'] = "ai", ['彩'] = "aya", ['明'] = "aki", ['昭'] = "aki", ['晃'] = "aki", ['章'] = "aki", ['秋'] = "aki", ['勝'] = "katsu", ['純'] = "jun", ['順'] = "jun", ['淳'] = "jun", ['潤'] = "jun", ['俊'] = "shun", ['春'] = "haru", ['晴'] = "haru", ['千'] = "chi", ['穂'] = "ho", ['保'] = "ho", ['帆'] = "ho", ['歩'] = "ho", ['星'] = "sei", ['聖'] = "sei", ['誠'] = "sei", ['成'] = "nari", ['則'] = "nori", ['典'] = "nori", ['徳'] = "nori", ['範'] = "nori", ['文'] = "fumi", ['幸'] = "yuki", ['之'] = "yuki", ['行'] = "yuki", ['雪'] = "yuki", ['恭'] = "kyo", ['京'] = "kyo", ['葉'] = "ha", ['羽'] = "ha", ['音'] = "ne", ['寧'] = "ne", ['衣'] = "i", ['依'] = "i", ['伊'] = "i", ['唯'] = "yui", ['夏'] = "ka", ['果'] = "ka", ['歌'] = "ka", ['架'] = "ka", ['瑠'] = "ru", ['留'] = "ru", ['流'] = "ru", ['琉'] = "ru", ['磨'] = "ma", ['馬'] = "ma", ['真'] = "ma", ['麻'] = "ma", ['摩'] = "ma", ['臣'] = "omi", ['彦'] = "hiko", ['久'] = "hisa", ['重'] = "shige", ['茂'] = "shige", ['光'] = "mitsu", ['満'] = "mitsu", ['充'] = "mitsu", ['汰'] = "ta", ['多'] = "ta", ['矢'] = "ya", ['耶'] = "ya", ['澄'] = "sumi", ['己'] = "ki", ['和'] = "kazu", ['都'] = "to", ['翼'] = "tsubasa", ['心'] = "shin", ['新'] = "shin", ['進'] = "shin", ['慎'] = "shin", ['晋'] = "shin", ['紳'] = "shin", ['蔵'] = "zo", ['造'] = "zo", ['三'] = "zo", ['象'] = "zo" };

    /// <summary>Romanizes a personal name: "Surname Given", each part separately (高柳 紀香 → Takayanagi Norika).</summary>
    public static string RomanizePerson(string name)
    {
        var tokens = name.Split(new[] { ' ', '\u3000', '・' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        // Unspaced 3–4 kanji names: the surname is usually the first two characters (中本幸太 → 中本 幸太).
        if (tokens.Count == 1 && tokens[0].Length is 3 or 4 && tokens[0].All(IsKanji))
            tokens = new List<string> { tokens[0][..2], tokens[0][2..] };
        var parts = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            var romaji = i > 0 && tok.All(IsKanji) ? GivenName(tok) : Word(tok);
            if (romaji.Length > 0) parts.Add(romaji);
        }
        return string.Join(' ', parts);
    }

    private static string Word(string tok) => EcjRomaji.Title(Regex.Replace(EcjRomaji.ToRomaji(tok), @"\s+", ""));

    /// <summary>Given name: one MeCab word (紀香 → Norika) else composed name readings (幸太 → Kota).</summary>
    private static string GivenName(string tok)
    {
        var spaced = EcjRomaji.ToRomaji(tok, spaced: true).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tok.Length == 1 || spaced.Length == 1)
            return Word(tok);
        if (GivenFirst.TryGetValue(tok[0], out var head) && tok.Skip(1).All(c => GivenRest.ContainsKey(c)))
            return EcjRomaji.Title(head + string.Concat(tok.Skip(1).Select(c => GivenRest[c])));
        return Word(tok);
    }

    /// <summary>Longest-match glossary tokenization; unknown runs go through Kawazu.</summary>
    public static string RomanizeCompanyBody(string body) => RomanizeCompanyBody(body, out _);

    /// <summary>ニ/二 read for 三 inside a known name (ホンダカーズニ重 → ホンダカーズ三重).</summary>
    public static string FixConfusables(string body)
    {
        var tokens = BuildTokenTable();
        var chars = body.ToCharArray();
        for (var i = 0; i < chars.Length - 1; i++)
        {
            if (chars[i] is not ('ニ' or '二')) continue;
            var rest = new string(chars, i + 1, chars.Length - i - 1);
            if (tokens.Keys.Any(k => k.Length >= 2 && k[0] == '三' && rest.StartsWith(k[1..], StringComparison.Ordinal))
                && !tokens.Keys.Any(k => k.Length >= 2 && k[0] == chars[i] && rest.StartsWith(k[1..], StringComparison.Ordinal)))
                chars[i] = '三';
        }
        return new string(chars);
    }

    public static string RomanizeCompanyBody(string body, out bool usedFuzzy)
    {
        usedFuzzy = false;
        var tokens = BuildTokenTable();
        var words = new List<string>();
        var unknown = new StringBuilder();
        void FlushUnknown()
        {
            if (unknown.Length == 0) return;
            var run = unknown.ToString();
            unknown.Clear();
            words.Add(EcjFieldValidator.ContainsCjk(run)
                ? EcjRomaji.Title(Regex.Replace(EcjRomaji.ToRomaji(run), @"\s+", ""))
                : run.Trim());
        }

        var i = 0;
        while (i < body.Length)
        {
            var ch = body[i];
            if (char.IsWhiteSpace(ch) || ch is '・' or '･')
            {
                FlushUnknown();
                i++;
                continue;
            }

            string? hit = null;
            for (var len = Math.Min(10, body.Length - i); len >= 1; len--)
            {
                var piece = body.Substring(i, len);
                if (tokens.TryGetValue(piece, out var en))
                {
                    hit = piece;
                    FlushUnknown();
                    words.Add(en);
                    break;
                }
            }
            if (hit is not null)
            {
                i += hit.Length;
                continue;
            }
            // Long dealer/brand names survive one or two OCR slips (ヨクカローラ → トヨタカローラ).
            if (unknown.Length == 0 && TryFuzzyToken(body, i, out var consumed, out var fuzzyEn))
            {
                FlushUnknown();
                words.Add(fuzzyEn);
                usedFuzzy = true;
                i += consumed;
                continue;
            }
            unknown.Append(ch);
            i++;
        }
        FlushUnknown();
        return Regex.Replace(string.Join(' ', words.Where(w => w.Length > 0)), @"\s+", " ").Trim();
    }

    private static bool TryFuzzyToken(string body, int start, out int consumed, out string english)
    {
        consumed = 0;
        english = string.Empty;
        var best = int.MaxValue;
        foreach (var (jp, en) in EcjCodeTables.CompanyTokens)
        {
            if (jp.Length < 6) continue;
            var maxDist = jp.Length / 3;
            for (var len = jp.Length - maxDist; len <= jp.Length + 1; len++)
            {
                if (len < 4 || start + len > body.Length) continue;
                var d = EcjFormLayout.Levenshtein(jp, body.Substring(start, len));
                if (d <= maxDist && (d < best || (d == best && len > consumed)))
                {
                    best = d;
                    consumed = len;
                    english = en;
                }
            }
        }
        return consumed > 0;
    }

    private static bool UsedKawazu(string body)
    {
        var tokens = BuildTokenTable();
        var rest = body;
        foreach (var k in tokens.Keys.OrderByDescending(k => k.Length))
            rest = rest.Replace(k, " ", StringComparison.Ordinal);
        return EcjFieldValidator.ContainsCjk(rest);
    }

    private static Dictionary<string, string>? _tokenTable;

    private static Dictionary<string, string> BuildTokenTable()
    {
        if (_tokenTable is not null) return _tokenTable;
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (jp, en) in EcjCodeTables.Terms)
        {
            if (jp.EndsWith('県') || jp.EndsWith('府') || jp == "東京都")
                d.TryAdd(jp[..^1], en);
        }
        foreach (var (jp, en) in EcjCodeTables.PlateOffices) d.TryAdd(jp, en);
        foreach (var (jp, en) in EcjCodeTables.Places) if (jp.Length >= 2) d.TryAdd(jp, en);
        foreach (var (jp, en) in EcjCodeTables.CompanyTokens) d[jp] = en;
        _tokenTable = d;
        return d;
    }

    public static bool LooksLikePersonalName(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "***") return false;
        if (EcjCodeTables.CompanySuffixRules.Any(r => text.Contains(r.EnglishSuffix, StringComparison.OrdinalIgnoreCase)
                                                   || text.Contains(r.Prefix, StringComparison.Ordinal)))
            return false;
        if (text.Contains(' ') && text.All(c => c == ' ' || char.IsLetter(c)))
            return true;
        return EcjFieldValidator.ContainsCjk(text) && text.Length is >= 2 and <= 12;
    }

    private static bool IsKanji(char c) => c is >= '\u4E00' and <= '\u9FFF' or '々';

    public void Dispose()
    {
    }
}
