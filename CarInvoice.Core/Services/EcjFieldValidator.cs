using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CarInvoice.Core.Services;

/// <summary>Outcome of normalizing + validating one OCR'd ECJ field.</summary>
public readonly record struct EcjFieldCheck(bool Ok, string Value, string Reason)
{
    public static EcjFieldCheck Pass(string value) => new(true, value, string.Empty);
    public static EcjFieldCheck Fail(string reason, string raw = "") => new(false, raw, reason);
}

/// <summary>
/// Strict per-field normalization/validation for source-language (Japanese) ECJ values.
/// Anything that fails is rejected rather than passed through, so printed labels and OCR
/// garbage never reach the review text boxes or the generated Word file.
/// </summary>
public static partial class EcjFieldValidator
{
    private static readonly string[] JpLabelFragments =
    {
        "氏名", "名称", "住所", "所有者", "使用者", "本拠", "種別", "用途", "形状", "定員", "積載", "重量",
        "排気", "燃料", "指定番号", "区分番号", "軸重", "登録番号", "年月日", "車台", "車名", "原動機",
        "輸出予定", "備考", "証明書", "事業用の別", "定格出力",
    };

    private static readonly string[] EnLabelWords =
    {
        "nameof", "address", "owner", "registration", "trademark", "model", "weight", "length", "width", "height",
        "classification", "capacity", "fuel", "specification", "fixednumber", "maxim", "carry", "export", "scheduled",
        "serial", "locality", "abode", "purpose", "typeofbody", "director", "month", "year",
    };

    private const string PlateKana = "あいうえかきくけこをさすせそたちつてとなにぬねのはひふほまみむめもやゆよらりるれろわ";

    public static bool ContainsCjk(string? s)
        => !string.IsNullOrEmpty(s) && s.Any(IsCjk);

    public static bool IsCjk(char c)
        => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF'
            or >= '\uF900' and <= '\uFAFF' or >= '\uFF66' and <= '\uFF9F' or '々' or '〆' or 'ヶ';

    /// <summary>True when text looks like a printed form label (JP or EN) rather than a value.</summary>
    public static bool LooksLikeLabel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (JpLabelFragments.Any(f => text.Contains(f, StringComparison.Ordinal))) return true;
        var key = EcjFormLayout.Key(text);
        return EnLabelWords.Any(w => key.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>Halfwidth + common OCR punctuation cleanup shared by all fields.</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var t = EcjOcrTextNormalizer.ToHalfWidth(raw)
            .Replace('\u3000', ' ')
            .Replace('－', '-').Replace('−', '-').Replace('—', '-').Replace('–', '-').Replace('‐', '-')
            .Replace('，', ',').Replace('．', '.');
        // ＊＊＊ is frequently read as 米米米 / ※※※.
        t = StarsRegex().Replace(t, "***");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    public static EcjFieldCheck Validate(string field, string? raw)
    {
        var t = Clean(raw);
        if (t.Length == 0) return EcjFieldCheck.Fail("empty");

        return field switch
        {
            "CertificateNo" => Match(t, @"(?<!\d)\d{4,6}(?!\d)", "certificate number"),
            "ArrangementNo" => ArrangementNo(t),
            "ChassisNo" => Chassis(t),
            "RegistrationNo" => Plate(t),
            "DateOfRegistration" or "ExportScheduledDay" or "IssueDate" => FullDate(t),
            "FirstRegDate" => YearMonth(t),
            "MakerTrademark" => Maker(t),
            "Model" => Model(t),
            "EngineModel" => Engine(t),
            "NameOfOwner" or "NameOfUser" => Party(t),
            "AddressOfOwner" or "AddressOfUser" or "LocalityOfPrincipalAbode" => Address(t),
            "ClassificationOfVehicle" => Vocab(t, ("普通", "普"), ("小型", "小"), ("軽自動車", "軽"), ("大型", "大"), ("Regular", "regular"), ("Small", "small")),
            "Use" => Vocab(t, ("乗用", "乗用"), ("乗用", "乗"), ("貨物", "貨"), ("乗合", "合"), ("特種", "特"), ("Passenger", "passenger")),
            "Purpose" => Vocab(t, ("自家用", "自家"), ("自家用", "家用"), ("事業用", "事業"), ("Private", "private"), ("Commercial", "commercial")),
            "ClassificationOfFuel" => Fuel(t),
            "TypeOfBody" => Body(t),
            "FixedNumber" => Seats(t),
            "MaximCarry" or "FrWeight" or "RfWeight" => Kg(t, 1, 99999, allowDash: true),
            "Weight" or "GrossWeight" => Kg(t, 300, 30000, allowDash: false),
            "FfWeight" or "RrWeight" => Kg(t, 150, 20000, allowDash: true),
            "EngineCapacity" => Capacity(t),
            "SpecificationNo" => Match(t, @"(?<!\d)\d{3,5}(?!\d)", "specification number"),
            "ClassificationNo" => Match(t, @"(?<!\d)\d{3,4}(?!\d)", "classification number"),
            "Length" => Cm(t, 200, 1300),
            "Width" => Cm(t, 100, 260),
            "Height" => Cm(t, 80, 400),
            _ => LooksLikeLabel(t) ? EcjFieldCheck.Fail("label text", t) : EcjFieldCheck.Pass(t),
        };
    }

    private static EcjFieldCheck Match(string t, string pattern, string what)
    {
        var m = Regex.Match(t.Replace(" ", ""), pattern);
        return m.Success ? EcjFieldCheck.Pass(m.Value) : EcjFieldCheck.Fail($"no valid {what}", t);
    }

    private static EcjFieldCheck ArrangementNo(string t)
    {
        var m = Regex.Match(t.Replace(" ", "").ToUpperInvariant(), @"[0-9][0-9A-Z]{11,19}");
        return m.Success ? EcjFieldCheck.Pass(m.Value) : EcjFieldCheck.Fail("no arrangement number", t);
    }

    private static EcjFieldCheck Chassis(string t)
    {
        var s = t.Replace(" ", "").ToUpperInvariant().Replace('一', '-').Replace('ー', '-');
        var m = Regex.Match(s, @"(?<![A-Z0-9])([A-Z][A-Z0-9]{1,6})-(\d{5,8})(?!\d)");
        return m.Success ? EcjFieldCheck.Pass($"{m.Groups[1].Value}-{m.Groups[2].Value}") : EcjFieldCheck.Fail("no chassis pattern", t);
    }

    /// <summary>Normalizes to "浜松 502 み 9092" (office, class, kana, serial).</summary>
    private static EcjFieldCheck Plate(string t)
    {
        var s = t.Replace('一', '-').Replace('ー', '-').Replace('・', ' ').Replace(':', ' ').Replace('：', ' ').Replace('.', ' ');
        var m = Regex.Match(s, @"(?<loc>[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}ヶ]{1,6}?)\s*(?<cls>\d{1,3})(?<clsx>[A-Z]{0,2})(?:(?<=\d{3})[1|Il])?\s*-?\s*(?<kana>[\p{IsHiragana}])\s*[-\s]*(?<num>[\d\s-]{1,7})");
        if (!m.Success)
            return EcjFieldCheck.Fail("no plate pattern", t);

        var loc = m.Groups["loc"].Value;
        var digits = m.Groups["cls"].Value;
        var letters = m.Groups["clsx"].Value;
        // Class is at most 3 characters (e.g. 300, 39A, 33). A letter after 3 digits is OCR noise.
        var cls = digits.Length >= 3 ? digits[..3] : digits + letters[..Math.Min(letters.Length, 3 - digits.Length)];
        var kana = m.Groups["kana"].Value;
        var num = new string(m.Groups["num"].Value.Where(char.IsDigit).ToArray());
        if (num.Length is < 1 or > 4) return EcjFieldCheck.Fail("bad plate serial", t);
        if (!PlateKana.Contains(kana, StringComparison.Ordinal)) return EcjFieldCheck.Fail("bad plate kana", t);

        // Snap office to the official list (exact, else unique 1-edit match).
        if (!EcjCodeTables.PlateOffices.ContainsKey(loc))
        {
            var candidates = EcjCodeTables.PlateOffices.Keys
                .Where(k => k.Length == loc.Length && EcjFormLayout.Levenshtein(k, loc) == 1)
                .ToList();
            if (candidates.Count == 1)
                loc = candidates[0];
            else
                return new EcjFieldCheck(false, $"{loc} {cls} {kana} {num}", "unknown plate office");
        }
        return EcjFieldCheck.Pass($"{loc} {cls} {kana} {num}");
    }

    private static EcjFieldCheck FullDate(string t)
    {
        var m = Regex.Match(t, @"^(?<d>\d{2})/(?<m>\d{2})/(?<y>\d{4})$");
        if (m.Success && IsDate(int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value)))
            return EcjFieldCheck.Pass(t);
        var conv = JapaneseEraConverter.Convert(t);
        m = Regex.Match(conv ?? string.Empty, @"^(?<d>\d{2})/(?<m>\d{2})/(?<y>\d{4})$");
        if (m.Success && IsDate(int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value)))
            return EcjFieldCheck.Pass(conv!);
        return EcjFieldCheck.Fail("no valid day/month/year", t);
    }

    private static EcjFieldCheck YearMonth(string t)
    {
        var m = Regex.Match(t, @"^(?<m>\d{2})/(?<y>\d{4})$");
        if (m.Success && IsDate(int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["m"].Value), 1))
            return EcjFieldCheck.Pass(t);
        var conv = JapaneseEraConverter.Convert(t);
        m = Regex.Match(conv ?? string.Empty, @"^(?<m>\d{2})/(?<y>\d{4})$");
        if (m.Success && IsDate(int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["m"].Value), 1))
            return EcjFieldCheck.Pass(conv!);
        return EcjFieldCheck.Fail("no valid month/year", t);
    }

    private static bool IsDate(int y, int m, int d)
        => y is >= 1950 and <= 2100 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m);

    private static readonly (string Canonical, string[] Keys)[] Makers =
    {
        ("トヨタ", new[] { "トヨタ", "ヨタ", "TOYOTA" }), ("ホンダ", new[] { "ホンダ", "ンダ", "HONDA" }),
        ("日産", new[] { "日産", "ニッサン", "NISSAN" }), ("スバル", new[] { "スバル", "SUBARU" }),
        ("マツダ", new[] { "マツダ", "MAZDA" }), ("スズキ", new[] { "スズキ", "SUZUKI" }),
        ("ダイハツ", new[] { "ダイハツ", "DAIHATSU" }), ("三菱", new[] { "三菱", "ミツビシ", "MITSUBISHI" }),
        ("レクサス", new[] { "レクサス", "LEXUS" }), ("いすゞ", new[] { "いすゞ", "いすず", "イスズ", "ISUZU" }),
        ("日野", new[] { "日野", "HINO" }), ("光岡", new[] { "光岡", "MITSUOKA" }),
        ("メルセデス・ベンツ", new[] { "メルセデス", "ベンツ" }), ("BMW", new[] { "BMW", "ビー・エム・ダブリュー" }),
        ("フォルクスワーゲン", new[] { "フォルクスワーゲン" }), ("アウディ", new[] { "アウディ" }),
    };

    private static EcjFieldCheck Maker(string t)
    {
        if (LooksLikeLabel(t)) return EcjFieldCheck.Fail("label text", t);
        var up = t.ToUpperInvariant();
        foreach (var (canonical, keys) in Makers)
            if (keys.Any(k => up.Contains(k, StringComparison.Ordinal)))
                return EcjFieldCheck.Pass(canonical);
        return EcjFieldCheck.Fail("unknown maker", t);
    }

    /// <summary>"[296] DAA-GP5" — maker code + emissions prefix + model code.</summary>
    private static EcjFieldCheck Model(string t)
    {
        var s = t.Replace(" ", "").ToUpperInvariant().Replace('一', '-').Replace('ー', '-');
        var m = Regex.Match(s, @"(?:[\[(1]?(?<code>\d{3})[\])JLIÍ|Л1]?)?(?<pre>[0-9A-Z]{2,4}?)-(?<mod>[A-Z0-9]{2,9})");
        if (!m.Success) return EcjFieldCheck.Fail("no model pattern", t);
        var pre = m.Groups["pre"].Value;
        var mod = m.Groups["mod"].Value;
        // Drop a trailing OCR-glued '.' or stray digit-only model codes.
        if (!Regex.IsMatch(mod, "[A-Z]")) return EcjFieldCheck.Fail("model code has no letters", t);
        if (!Regex.IsMatch(pre, "[A-Z]")) return EcjFieldCheck.Fail("bad emissions prefix", t);
        // "[133]IDBA-GP7": the closing bracket glued to the prefix is read as I/J/L/1.
        if (pre.Length == 4 && pre[0] is 'I' or 'J' or 'L' or '1' or '|' && Regex.IsMatch(pre[1..], "^[0-9A-Z]{3}$") && m.Groups["code"].Success)
            pre = pre[1..];
        var code = m.Groups["code"].Success ? m.Groups["code"].Value : string.Empty;
        var value = string.IsNullOrEmpty(code) ? $"{pre}-{mod}" : $"[{code}] {pre}-{mod}";
        return EcjFieldCheck.Pass(value);
    }

    private static EcjFieldCheck Engine(string t)
    {
        var s = Regex.Replace(t.ToUpperInvariant(), @"[\s.,·・'`""!]", "").Replace('一', '-').Replace('ー', '-').Trim('-');
        if (s.Length == 0) return EcjFieldCheck.Fail("empty engine", t);
        // Snap to known engine codes using OCR confusion classes (7/2↔Z, 0↔O, 1↔I/L, 5↔S, 8↔B).
        var known = EcjCodeTables.EngineCodes;
        var exact = known.FirstOrDefault(k => k.Equals(s, StringComparison.Ordinal));
        if (exact is not null) return EcjFieldCheck.Pass(exact);
        var snapped = known.Where(k => Confusable(k) == Confusable(s)).Distinct().ToList();
        if (snapped.Count == 1) return EcjFieldCheck.Pass(snapped[0]);
        if (Regex.IsMatch(s, @"^[A-Z0-9]{2,5}(?:-[A-Z0-9]{1,4})?$") && Regex.IsMatch(s, "[A-Z]") && Regex.IsMatch(s, @"\d"))
            return EcjFieldCheck.Pass(s);
        return EcjFieldCheck.Fail("no engine code", t);
    }

    private static string Confusable(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(c switch
            {
                '7' or '2' => 'Z', '0' or 'D' or 'Q' => 'O', '1' or 'I' or 'L' or '!' or '|' => 'I', '5' => 'S', '8' => 'B', '6' => 'G',
                _ => c,
            });
        }
        return sb.ToString();
    }

    private static EcjFieldCheck Party(string t)
    {
        if (t.Contains("***", StringComparison.Ordinal)) return EcjFieldCheck.Pass("***");
        var s = t.Trim(' ', '-', '_', '|', '.', ',', '「', '」', '[', ']', '!');
        if (LooksLikeLabel(s)) return EcjFieldCheck.Fail("label text", t);
        if (!ContainsCjk(s) && !Regex.IsMatch(s, "[A-Za-z]{2,}")) return EcjFieldCheck.Fail("no name text", t);
        if (s.Count(char.IsDigit) > 3) return EcjFieldCheck.Fail("name contains digits", t);
        return EcjFieldCheck.Pass(s);
    }

    private static EcjFieldCheck Address(string t)
    {
        if (t.Contains("***", StringComparison.Ordinal)) return EcjFieldCheck.Pass("***");
        var s = t;
        var code = string.Empty;
        // Trailing municipality code e.g. [22520 0183] (OCR may drop brackets/spaces or read ']' as '1').
        var cm = Regex.Match(s, @"[\[「(]?\s*(?<a>\d{5})[\s-]*(?<b>\d{4})?\d?\s*[\]」)1]?\s*$");
        var hasPrefix = cm.Success && cm.Index > 0;
        if (hasPrefix)
        {
            var head = s[..cm.Index];
            // Only treat as a code when separated from the street number (bracket or space).
            if (Regex.IsMatch(cm.Value, @"^[\[「(]|^\s") || head.EndsWith(' '))
            {
                code = cm.Groups["b"].Success ? $" [{cm.Groups["a"].Value} {cm.Groups["b"].Value}]" : $" [{cm.Groups["a"].Value}]";
                s = head.Trim();
            }
        }
        s = s.Trim(' ', '-', '_', '|', '「', '」', '[', ']');
        if (LooksLikeLabel(s)) return EcjFieldCheck.Fail("label text", t);
        if (!ContainsCjk(s)) return EcjFieldCheck.Fail("no Japanese address text", t);
        s = CorrectAddressOcr(s);
        return EcjFieldCheck.Pass(s + code);
    }

    private static readonly char[] CityConfusables = { '車', '電', '巾', '币', '帀', '甫' };

    /// <summary>
    /// Repairs systematic RapidOCR confusions in printed addresses using the address structure:
    /// a dropped first prefecture character (重県 → 三重県), 市 read as 車/電 right after the city name,
    /// 中 read as 車 when that yields a known place (車央 → 中央), and 1 read as 丁/円 where a number is expected.
    /// </summary>
    public static string CorrectAddressOcr(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var prefectures = EcjCodeTables.Terms.Select(t => t.Japanese)
            .Where(j => j.Length >= 3 && (j.EndsWith('県') || j.EndsWith('府') || j is "東京都" or "北海道"))
            .Distinct().ToList();

        var pref = prefectures.FirstOrDefault(p => s.StartsWith(p, StringComparison.Ordinal));
        if (pref is null)
        {
            var dropped = prefectures.Where(p => s.StartsWith(p[1..], StringComparison.Ordinal)).ToList();
            if (dropped.Count == 1)
            {
                pref = dropped[0];
                s = pref[0] + s;
            }
            else
            {
                var swapped = prefectures.Where(p => s.Length >= p.Length && p[^1] == s[p.Length - 1]
                                                     && EcjFormLayout.Levenshtein(p, s[..p.Length]) == 1).ToList();
                if (swapped.Count == 1)
                {
                    pref = swapped[0];
                    s = pref + s[pref.Length..];
                }
            }
        }

        var start = pref?.Length ?? 0;
        // 市 misread right after a 2–4 character city name, with no other municipal suffix before it.
        if (!s[start..].Contains('市') || s.IndexOf('市', start) > start + 5)
        {
            for (var i = start + 2; i <= Math.Min(start + 4, s.Length - 2); i++)
            {
                if (Array.IndexOf(CityConfusables, s[i]) < 0) continue;
                var name = s[start..i];
                if (name.Any(c => c is '市' or '区' or '郡' or '町' or '村') || !name.All(IsCjk)) break;
                s = s[..i] + '市' + s[(i + 1)..];
                break;
            }
        }

        // 中 misread as 車 when the corrected two-character name is a known place (車央 → 中央, 車島 → 中島).
        var sb = new StringBuilder(s);
        for (var i = 0; i + 1 < sb.Length; i++)
        {
            if (sb[i] != '車') continue;
            var fixedName = "中" + sb[i + 1];
            if (EcjCodeTables.Places.ContainsKey(fixedName) && !EcjCodeTables.Places.ContainsKey("車" + sb[i + 1]))
                sb[i] = '中';
        }
        s = sb.ToString();

        // 1 misread as 丁 / 円 where a number must follow a dash ("14-丁6" → "14-16", "381一円" → "381-1").
        s = Regex.Replace(s, @"(?<=\d[-－一ー])[丁円](?=\d|$|\s|\[)", "1");
        s = Regex.Replace(s, @"(?<=\d)[一ー－](?=\d)", "-");
        return s;
    }

    private static EcjFieldCheck Vocab(string t, params (string Canonical, string Key)[] options)
    {
        foreach (var (canonical, key) in options)
            if (t.Contains(key, StringComparison.OrdinalIgnoreCase))
                return EcjFieldCheck.Pass(canonical);
        return EcjFieldCheck.Fail("not a known value", t);
    }

    private static EcjFieldCheck Fuel(string t)
    {
        var s = t.Replace(" ", "");
        if (s.Contains("軽油") || s.Contains("ディーゼル", StringComparison.Ordinal)) return EcjFieldCheck.Pass("軽油");
        if (s.Contains("電気") && (s.Contains("リン") || s.Contains("ガソ"))) return EcjFieldCheck.Pass("ガソリン・電気");
        if (s.Contains("リン") || s.Contains("ガソ") || s.Contains("ソリ") || s.Contains("ガン") || s.Contains("Petrol", StringComparison.OrdinalIgnoreCase))
            return EcjFieldCheck.Pass("ガソリン");
        if (s.Contains("電気")) return EcjFieldCheck.Pass("電気");
        if (s.Contains("LPG", StringComparison.OrdinalIgnoreCase)) return EcjFieldCheck.Pass("LPG");
        if (s.Contains("CNG", StringComparison.OrdinalIgnoreCase)) return EcjFieldCheck.Pass("CNG");
        return EcjFieldCheck.Fail("unknown fuel", t);
    }

    private static readonly (string Canonical, string[] Keys)[] Bodies =
    {
        ("ステーションワゴン", new[] { "ステーション", "ワゴン", "ションワ" }), ("箱型", new[] { "箱型", "箱" }),
        ("幌型", new[] { "幌" }), ("セダン", new[] { "セダン" }), ("ハッチバック", new[] { "ハッチ" }),
        ("クーペ", new[] { "クーペ" }), ("オープン", new[] { "オープン" }), ("キャブオーバ", new[] { "キャブ" }),
        ("ボンネット", new[] { "ボンネット" }), ("バン", new[] { "バン" }), ("トラック", new[] { "トラック" }),
        ("ダンプ", new[] { "ダンプ" }), ("ステーションワゴン", new[] { "Station", "station" }),
    };

    private static EcjFieldCheck Body(string t)
    {
        var code = Regex.Match(t.Replace(" ", ""), @"[\[(]?(\d{3})[\])]?");
        var suffix = code.Success ? $" [{code.Groups[1].Value}]" : string.Empty;
        foreach (var (canonical, keys) in Bodies)
            if (keys.Any(k => t.Contains(k, StringComparison.Ordinal)))
                return EcjFieldCheck.Pass(canonical + suffix);
        return EcjFieldCheck.Fail("unknown body type", t);
    }

    private static EcjFieldCheck Seats(string t)
    {
        var m = Regex.Match(t.Replace(" ", ""), @"(?<!\d)(\d{1,2})(?!\d)");
        if (!m.Success) return EcjFieldCheck.Fail("no seat count", t);
        var n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        // Printed as "5人"; the 人 glyph is often misread as a digit (e.g. "78"), so 2-digit reads above 29
        // are rejected and re-read from a tighter crop instead of being guessed.
        return n is >= 1 and <= 29 ? EcjFieldCheck.Pass($"{n}人") : EcjFieldCheck.Fail("seat count out of range", t);
    }

    private static EcjFieldCheck Kg(string t, int min, int max, bool allowDash)
    {
        var s = t.Replace(",", "").Replace(" ", "");
        var m = Regex.Match(s, @"(?<!\d)(\d{2,5})(?!\d)");
        if (m.Success)
        {
            var n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (n >= min && n <= max) return EcjFieldCheck.Pass($"{n} kg");
        }
        if (allowDash && !Regex.IsMatch(s, @"\d")) return EcjFieldCheck.Pass("- kg");
        return EcjFieldCheck.Fail("no valid weight", t);
    }

    private static EcjFieldCheck Cm(string t, int min, int max)
    {
        var s = t.Replace(",", "").Replace(" ", "");
        foreach (Match m in Regex.Matches(s, @"\d{2,4}"))
        {
            var v = m.Value;
            // "395日"/"1521" style: printed cm superscript read as an extra digit.
            for (var len = Math.Min(4, v.Length); len >= 2; len--)
            {
                var n = int.Parse(v[..len], CultureInfo.InvariantCulture);
                if (n >= min && n <= max) return EcjFieldCheck.Pass($"{n} cm");
            }
        }
        return EcjFieldCheck.Fail("no valid dimension", t);
    }

    private static EcjFieldCheck Capacity(string t)
    {
        var s = t.Replace(" ", "");
        var lit = Regex.Match(s, @"(?<!\d)(\d)[.,](\d{2})");
        if (lit.Success) return EcjFieldCheck.Pass($"{lit.Groups[1].Value}.{lit.Groups[2].Value} L");
        var m = Regex.Match(s, @"(?<!\d)(\d{3,5})");
        if (m.Success)
        {
            var d = m.Groups[1].Value;
            // Printed "1.49" + kW/L superscript → "1491"; cc values (e.g. 1496cc) are ≥ 4 digits followed by cc.
            if (s.Contains("cc", StringComparison.OrdinalIgnoreCase) && d.Length >= 3)
                return EcjFieldCheck.Pass($"{int.Parse(d, CultureInfo.InvariantCulture) / 1000.0:0.00} L".Replace(',', '.'));
            return EcjFieldCheck.Pass($"{d[0]}.{d.Substring(1, 2)} L");
        }
        return EcjFieldCheck.Fail("no engine capacity", t);
    }

    // ＊＊＊ comes back as 米米米 / ※※※, and at 3× sometimes as 水水水 / 木木木 (isolated runs only).
    [GeneratedRegex(@"[米※＊*](?:\s?[米※＊*]){1,}|(?<!\p{IsCJKUnifiedIdeographs})[水木氺](?:\s?[水木氺米※＊*]){2,}(?!\p{IsCJKUnifiedIdeographs})")]
    private static partial Regex StarsRegex();
}
