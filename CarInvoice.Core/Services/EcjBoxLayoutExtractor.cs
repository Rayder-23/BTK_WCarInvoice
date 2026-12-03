using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CarInvoice.Core.DTOs;

namespace CarInvoice.Core.Services;

/// <summary>
/// Assigns single-pass RapidOCR page boxes to ECJ fields using the printed bilingual form labels
/// as anchors (<see cref="EcjFormLayout"/>), validates every value (<see cref="EcjFieldValidator"/>),
/// and re-reads only the cells that fail validation from tighter crops (upscaled / binarized).
/// </summary>
public static partial class EcjBoxLayoutExtractor
{
    /// <summary>Reads a page-pixel region with a crop variant; returns boxes in page pixel coordinates.</summary>
    public delegate IReadOnlyList<EcjOcrBox> RegionReader(float x0, float y0, float x1, float y1, int variant);

    /// <summary>Crop variants: 0 = 1×, 1 = 2×, 2 = 1× binarized, 3 = 2× binarized.</summary>
    public const int VariantCount = 4;

    private static readonly string[] SimpleFields =
    {
        "CertificateNo", "ArrangementNo", "RegistrationNo", "ChassisNo", "MakerTrademark", "Model", "EngineModel",
        "ClassificationOfVehicle", "Use", "Purpose", "TypeOfBody", "FixedNumber", "MaximCarry", "Weight", "GrossWeight",
        "SpecificationNo", "ClassificationNo", "Length", "Width", "Height", "FfWeight", "FrWeight", "RfWeight", "RrWeight",
    };

    private static readonly HashSet<string> DashDefaultFields = new(StringComparer.Ordinal) { "MaximCarry", "FrWeight", "RfWeight" };

    // Halftone background defeats the detector on wide-spaced Latin text; try binarized crops first.
    private static readonly int[] BinarizedFirst = { 2, 3, 0, 1 };
    private static readonly int[] RawFirst = { 0, 1, 2, 3 };

    public static EcjLayoutResult Extract(IReadOnlyList<EcjOcrBox> boxes, int pageWidth, int pageHeight, RegionReader? reader)
    {
        var tf = EcjFormLayout.FitTransform(boxes, pageWidth, pageHeight, out var anchors);
        var ctx = new Ctx(boxes, tf, reader);
        var result = new EcjLayoutResult
        {
            Boxes = boxes,
            RawText = BuildRawText(boxes),
            AnchorsMatched = anchors,
        };
        if (anchors < 4)
            result.Warnings.Add($"Only {anchors} printed form labels were recognised; field positions may be unreliable.");

        foreach (var field in SimpleFields)
        {
            var order = field is "EngineModel" ? BinarizedFirst : RawFirst;
            if (ctx.TryField(field, field, order, out var value, out var conf))
            {
                result.Fields[field] = value;
                result.Confidence[field] = conf;
            }
            else if (DashDefaultFields.Contains(field) && !ctx.CellHasDigits(field))
            {
                result.Fields[field] = "- kg";
                result.Confidence[field] = 0.5f;
            }
        }

        // Engine capacity + fuel share one printed row ("1.49 kW ガソリン" often comes back as one box).
        foreach (var f in new[] { "EngineCapacity", "ClassificationOfFuel" })
        {
            if (ctx.TryField(f, "CapacityAndFuel", RawFirst, out var v, out var c))
            {
                result.Fields[f] = v;
                result.Confidence[f] = c;
            }
        }

        foreach (var f in new[] { "NameOfOwner", "NameOfUser" })
            ctx.BestOf(f, PartyScore, result);
        foreach (var f in new[] { "AddressOfOwner", "AddressOfUser", "LocalityOfPrincipalAbode" })
            ctx.BestOf(f, AddressScore, result);
        // When the user is the owner the form prints *** for the user's name and address.
        if (result.Fields.GetValueOrDefault("NameOfUser") == "***" && !result.Fields.ContainsKey("AddressOfUser"))
        {
            result.Fields["AddressOfUser"] = "***";
            result.Confidence["AddressOfUser"] = result.Confidence.GetValueOrDefault("NameOfUser");
        }

        var dateAlternatives = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (field, cols) in EcjFormLayout.DateCells)
        {
            var date = ctx.ReadDate(field, cols);
            if (date is not null)
            {
                dateAlternatives[field] = date.Value.Alternatives;
                result.Fields[field] = date.Value.Text;
                result.Confidence[field] = date.Value.Conf;
                if (date.Value.Uncertain) result.NeedsReview.Add(field);
            }
        }

        // Issue date fallback: 申請年月日 line in 備考 (same date as the footer).
        if (!result.Fields.ContainsKey("IssueDate"))
        {
            var app = ctx.ApplicationDate(result.Fields.GetValueOrDefault("ExportScheduledDay"));
            if (app is not null)
            {
                result.Fields["IssueDate"] = app;
                result.NeedsReview.Add("IssueDate");
                result.Warnings.Add("Issue date read from the 申請年月日 (date of application) line in the remarks.");
            }
        }

        var application = ctx.ApplicationDate(result.Fields.GetValueOrDefault("ExportScheduledDay"));
        if (application is not null)
        {
            dateAlternatives.TryAdd("IssueDate", new List<string>());
            dateAlternatives["IssueDate"].Add(application);
        }
        CrossCheckValidity(result, dateAlternatives);
        return result;
    }

    /// <summary>
    /// Export Certificates are valid for 6 months: export-scheduled day = issue date + 6 months − 1 day.
    /// Used to cross-check (and, when one is missing, derive) the two dates.
    /// </summary>
    private static void CrossCheckValidity(EcjLayoutResult r, IReadOnlyDictionary<string, List<string>> alternatives)
    {
        static DateTime? P(string? s) => DateTime.TryParseExact(s ?? "", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        static bool Consistent(DateTime issueDate, DateTime exportDate) => issueDate.AddMonths(6).AddDays(-1) == exportDate;
        var issue = P(r.Fields.GetValueOrDefault("IssueDate"));
        var export = P(r.Fields.GetValueOrDefault("ExportScheduledDay"));
        if (issue is { } i && export is { } e)
        {
            if (!Consistent(i, e))
            {
                // Try the runner-up digit readings (and the 申請年月日 line) for a consistent pair.
                var issueAlts = new List<string> { r.Fields["IssueDate"] };
                issueAlts.AddRange(alternatives.GetValueOrDefault("IssueDate") ?? new List<string>());
                var exportAlts = new List<string> { r.Fields["ExportScheduledDay"] };
                exportAlts.AddRange(alternatives.GetValueOrDefault("ExportScheduledDay") ?? new List<string>());
                var fix = issueAlts.Select((a, ia) => (a, ia))
                    .SelectMany(x => exportAlts.Select((b, eb) => (Issue: x.a, Export: b, Rank: x.ia + eb)))
                    .Where(x => P(x.Issue) is { } pi && P(x.Export) is { } pe && Consistent(pi, pe))
                    .OrderBy(x => x.Rank)
                    .FirstOrDefault();
                if (fix.Issue is not null)
                {
                    r.Fields["IssueDate"] = fix.Issue;
                    r.Fields["ExportScheduledDay"] = fix.Export;
                    return;
                }

                r.NeedsReview.Add("IssueDate");
                r.NeedsReview.Add("ExportScheduledDay");
                r.Warnings.Add($"Issue date {i:dd/MM/yyyy} and export-scheduled day {e:dd/MM/yyyy} are not 6 months apart; please check both.");
            }
        }
        else if (issue is { } i2)
        {
            r.Fields["ExportScheduledDay"] = i2.AddMonths(6).AddDays(-1).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            r.NeedsReview.Add("ExportScheduledDay");
            r.Warnings.Add("Export-scheduled day was derived from the issue date (6-month validity); please confirm.");
        }
        else if (export is { } e2)
        {
            r.Fields["IssueDate"] = e2.AddDays(1).AddMonths(-6).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            r.NeedsReview.Add("IssueDate");
            r.Warnings.Add("Issue date was derived from the export-scheduled day (6-month validity); please confirm.");
        }
    }

    /// <summary>Row-grouped page text (top-to-bottom, left-to-right).</summary>
    public static string BuildRawText(IReadOnlyList<EcjOcrBox> boxes)
    {
        if (boxes.Count == 0) return string.Empty;
        var medianH = boxes.Select(b => b.Height).OrderBy(h => h).ElementAt(boxes.Count / 2);
        var sb = new StringBuilder();
        var row = new List<EcjOcrBox>();
        float? rowY = null;
        foreach (var b in boxes.OrderBy(b => b.CenterY))
        {
            if (rowY is not null && Math.Abs(b.CenterY - rowY.Value) > medianH * 0.6f)
            {
                sb.AppendLine(string.Join(" ", row.OrderBy(x => x.X0).Select(x => x.Text.Trim())));
                row.Clear();
                rowY = null;
            }
            row.Add(b);
            rowY ??= b.CenterY;
        }
        if (row.Count > 0) sb.AppendLine(string.Join(" ", row.OrderBy(x => x.X0).Select(x => x.Text.Trim())));
        return sb.ToString().Trim();
    }

    private static double PartyScore(string v)
    {
        if (v == "***") return 10;
        double score = 0;
        var rule = EcjCodeTables.CompanySuffixRules.FirstOrDefault(r => v.Contains(r.Prefix, StringComparison.Ordinal));
        if (rule is not null) score += 2;
        var body = rule is null ? v : v.Replace(rule.Prefix, "", StringComparison.Ordinal);
        var bodyChars = body.Count(EcjFieldValidator.IsCjk);
        if (bodyChars > 0 && rule is not null)
        {
            var covered = 0;
            foreach (var k in EcjCodeTables.CompanyTokens.Keys.Concat(EcjCodeTables.PlateOffices.Keys).OrderByDescending(k => k.Length))
            {
                if (body.Contains(k, StringComparison.Ordinal))
                {
                    covered += k.Length;
                    body = body.Replace(k, "", StringComparison.Ordinal);
                }
            }
            score += 3.0 * covered / bodyChars;
        }
        score -= v.Count(c => !EcjFieldValidator.IsCjk(c) && !char.IsLetterOrDigit(c) && c != ' ') * 0.5;
        return score;
    }

    private static double AddressScore(string v)
    {
        if (v == "***") return 10;
        double score = 0;
        if (EcjCodeTables.Terms.Any(t => (t.Japanese.EndsWith('県') || t.Japanese.EndsWith('府') || t.Japanese is "北海道" or "東京都")
                                        && v.StartsWith(t.Japanese, StringComparison.Ordinal)))
            score += 3;
        score += Math.Min(3, EcjCodeTables.Places.Keys.Where(k => k.Length >= 2).Count(k => v.Contains(k, StringComparison.Ordinal)));
        score += Regex.Matches(v, "[市区郡町村]").Count * 0.5;
        if (Regex.IsMatch(v, @"\d")) score += 1;
        // Prefer the most complete read: street numbers and the trailing municipality code.
        var head = Regex.Replace(v, @"\[[^\]]*\]\s*$", "");
        score += Math.Min(2.0, head.Count(char.IsDigit) * 0.25);
        if (Regex.IsMatch(v, @"\[\d{5}(?: \d{4})?\]$")) score += 0.5 + (Regex.IsMatch(v, @"\d{4}\]$") ? 0.5 : 0);
        score -= v.Count(c => !EcjFieldValidator.IsCjk(c) && !char.IsLetterOrDigit(c) && c is not (' ' or '-' or '[' or ']')) * 0.5;
        return score;
    }

    /// <summary>Fixes small kana that cannot follow the previous kana (トョタ → トヨタ), a common OCR confusion.</summary>
    internal static string FixSmallKana(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        const string iRow = "きしちにひみりぎじぢびぴキシチニヒミリギジヂビピ";
        var map = new Dictionary<char, char> { ['ョ'] = 'ヨ', ['ャ'] = 'ヤ', ['ュ'] = 'ユ', ['ょ'] = 'よ', ['ゃ'] = 'や', ['ゅ'] = 'ゆ' };
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (map.TryGetValue(chars[i], out var big) && (i == 0 || !iRow.Contains(chars[i - 1])))
                chars[i] = big;
        }
        return new string(chars);
    }

    private sealed class Ctx
    {
        private readonly IReadOnlyList<EcjOcrBox> _boxes;
        private readonly EcjFormTransform _tf;
        private readonly RegionReader? _reader;
        private readonly Dictionary<(string, int), IReadOnlyList<EcjOcrBox>> _cache = new();

        public Ctx(IReadOnlyList<EcjOcrBox> boxes, EcjFormTransform tf, RegionReader? reader)
        {
            _boxes = boxes;
            _tf = tf;
            _reader = reader;
        }

        private List<EcjOcrBox> InCell(IEnumerable<EcjOcrBox> boxes, EcjCanonRect cell)
            => boxes.Where(b =>
                {
                    var (x, y) = _tf.Center(b);
                    return cell.Contains(x, y);
                })
                .OrderBy(b => _tf.Center(b).Y > cell.Y0 + (cell.Y1 - cell.Y0) * 0.75f ? 1 : 0)
                .ThenBy(b => b.X0)
                .ToList();

        private string Join(List<EcjOcrBox> list)
        {
            var sb = new StringBuilder();
            EcjOcrBox? prev = null;
            foreach (var b in list)
            {
                if (EcjFieldValidator.LooksLikeLabel(b.Text) && !Regex.IsMatch(b.Text, @"\d{3}"))
                    continue; // printed label inside the cell
                if (prev is not null)
                {
                    var gap = (b.X0 - prev.X1) / _tf.ScaleX;
                    sb.Append(gap > 4 ? " " : "");
                }
                sb.Append(b.Text.Trim());
                prev = b;
            }
            return sb.ToString().Trim();
        }

        private IReadOnlyList<EcjOcrBox> Variant(string cellName, int variant)
        {
            if (_reader is null) return Array.Empty<EcjOcrBox>();
            if (_cache.TryGetValue((cellName, variant), out var cached)) return cached;
            var cell = EcjFormLayout.Cells[cellName];
            var (x0, y0, x1, y1) = _tf.ToPage(cell);
            IReadOnlyList<EcjOcrBox> read;
            try
            {
                read = _reader(x0, y0, x1, y1, variant);
            }
            catch
            {
                read = Array.Empty<EcjOcrBox>();
            }
            _cache[(cellName, variant)] = read;
            return read;
        }

        private IEnumerable<(string Text, float Conf)> Candidates(string cellName, int[] order)
        {
            var cell = EcjFormLayout.Cells[cellName];
            var page = InCell(_boxes, cell);
            yield return (Join(page), page.Count > 0 ? page.Average(b => b.Score) : 0f);
            foreach (var v in order)
            {
                var boxes = InCell(Variant(cellName, v), cell);
                yield return (Join(boxes), boxes.Count > 0 ? boxes.Average(b => b.Score) : 0f);
            }
        }

        public bool CellHasDigits(string cellName)
        {
            var page = InCell(_boxes, EcjFormLayout.Cells[cellName]);
            return page.Any(b => Regex.IsMatch(b.Text, @"\d{2}"));
        }

        public bool TryField(string field, string cellName, int[] order, out string value, out float conf)
        {
            foreach (var (text, c) in Candidates(cellName, order))
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var check = EcjFieldValidator.Validate(field, text);
                if (check.Ok)
                {
                    value = check.Value;
                    conf = c;
                    return true;
                }
            }
            value = string.Empty;
            conf = 0;
            return false;
        }

        public void BestOf(string field, Func<string, double> score, EcjLayoutResult result)
        {
            var cell = EcjFormLayout.Cells[field];
            var options = new List<(string Value, float Conf, double Score)>();
            var page = InCell(_boxes, cell);
            void Consider(List<EcjOcrBox> list)
            {
                var text = FixSmallKana(Join(list));
                var check = EcjFieldValidator.Validate(field, text);
                if (check.Ok)
                    options.Add((check.Value, list.Count > 0 ? list.Average(b => b.Score) : 0f, score(check.Value)));
            }
            Consider(page);
            // "***" is unambiguous; otherwise compare against binarized re-reads (they recover faint strokes).
            if (!(options.Count == 1 && options[0].Value == "***"))
            {
                Consider(InCell(Variant(field, 2), cell));
                Consider(InCell(Variant(field, 3), cell));
            }
            // Faint "＊＊＊" can be missed entirely at 1–2×; try plain 2× and 3× before giving up.
            foreach (var v in new[] { 1, 4, 5 })
            {
                if (options.Count > 0) break;
                Consider(InCell(Variant(field, v), cell));
            }
            if (options.Count == 0)
                return;
            var best = options.OrderByDescending(o => o.Score).First(); // stable: page wins ties
            result.Fields[field] = best.Value;
            result.Confidence[field] = best.Conf;
            if (options.Select(o => o.Value).Distinct().Count() > 1 && best.Value != "***")
                result.NeedsReview.Add(field);
        }

        public (string Text, float Conf, bool Uncertain, List<string> Alternatives)? ReadDate(string field, EcjFormLayout.DateColumns cols)
        {
            var cell = EcjFormLayout.Cells[field];
            // Weighted votes per component across the page pass and the upscaled / binarized re-reads.
            var years = new Dictionary<int, double>();
            var months = new Dictionary<int, double>();
            var days = new Dictionary<int, double>();
            float conf = 0;

            static void Vote(Dictionary<int, double> votes, int value, double weight)
                => votes[value] = votes.GetValueOrDefault(value) + weight;

            void Absorb(IEnumerable<EcjOcrBox> boxes, double weight)
            {
                foreach (var b in boxes)
                {
                    var text = EcjOcrTextNormalizer.ToHalfWidth(b.Text);
                    foreach (Match m in Regex.Matches(text, @"\d+"))
                    {
                        var frac = (m.Index + m.Length / 2f) / Math.Max(1, text.Length);
                        var px = b.X0 + b.Width * frac;
                        var (cx, _) = _tf.ToCanon(px, b.CenterY);
                        var n = int.Parse(m.Value.Length > 4 ? m.Value[..4] : m.Value, CultureInfo.InvariantCulture);
                        var w = weight * Math.Max(0.3, b.Score);
                        if (m.Value.Length == 4 && n is >= 1950 and <= 2100)
                        {
                            Vote(years, n, w);
                            conf = Math.Max(conf, b.Score);
                        }
                        else if (m.Value.Length <= 2)
                        {
                            if (cx >= cols.MonthX0 - 4 && cx <= cols.MonthX1 + 4 && n is >= 1 and <= 12)
                                Vote(months, n, w);
                            else if (cols.HasDay && cx >= cols.DayX0 - 4 && cx <= cols.DayX1 + 4 && n is >= 1 and <= 31)
                                Vote(days, n, w);
                        }
                    }
                }
            }

            bool Complete() => years.Count > 0 && months.Count > 0 && (!cols.HasDay || days.Count > 0);

            Absorb(InCell(_boxes, cell), 1.0);
            // Always get a second opinion from the 2× crops (thin digits like 1 / 6 vs 5 are fragile).
            Absorb(InCell(Variant(field, 1), cell), 1.0);
            Absorb(InCell(Variant(field, 3), cell), 0.9);
            if (!Complete())
            {
                Absorb(InCell(Variant(field, 0), cell), 0.8);
                Absorb(InCell(Variant(field, 2), cell), 0.8);
            }
            // Still missing a single-digit month/day: read just that column at 3×.
            if (months.Count == 0) AbsorbColumn(field, cols.MonthX0, cols.MonthX1, Absorb);
            if (cols.HasDay && days.Count == 0) AbsorbColumn(field, cols.DayX0, cols.DayX1, Absorb);

            static int? Pick(Dictionary<int, double> votes) => votes.Count == 0 ? null : votes.OrderByDescending(kv => kv.Value).First().Key;
            int? year = Pick(years), month = Pick(months), day = Pick(days);
            var uncertainVotes = months.Count > 1 || days.Count > 1 || years.Count > 1;

            var uncertain = false;
            if (year is null)
            {
                // Era fallback (令和8 → 2026).
                var era = Join(InCell(_boxes, EcjFormLayout.Cells[field + ".Era"]));
                var em = Regex.Match(EcjOcrTextNormalizer.ToHalfWidth(era), @"(令和|平成|昭和)\D{0,2}(\d{1,2})");
                if (em.Success)
                {
                    var conv = JapaneseEraConverter.Convert($"{em.Groups[1].Value}{em.Groups[2].Value}年1月1日");
                    if (DateTime.TryParseExact(conv, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    {
                        year = d.Year;
                        uncertain = true;
                    }
                }
            }

            uncertain |= uncertainVotes;
            if (year is null || month is null) return null;

            // Runner-up readings (ranked) for the validity cross-check.
            static List<int> Ranked(Dictionary<int, double> votes, int? fallback)
                => votes.Count == 0 ? (fallback is null ? new List<int>() : new List<int> { fallback.Value })
                    : votes.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(3).ToList();
            var ys = Ranked(years, year);
            var ms = Ranked(months, month);
            var ds = cols.HasDay ? Ranked(days, day) : new List<int> { 1 };
            var alternatives = (from yi in Enumerable.Range(0, ys.Count)
                                from mi in Enumerable.Range(0, ms.Count)
                                from di in Enumerable.Range(0, ds.Count)
                                where (yi + mi + di) is > 0 and <= 2
                                      && ds[di] <= DateTime.DaysInMonth(ys[yi], ms[mi])
                                orderby yi + mi + di
                                select cols.HasDay ? $"{ds[di]:00}/{ms[mi]:00}/{ys[yi]}" : $"{ms[mi]:00}/{ys[yi]}").ToList();

            if (!cols.HasDay)
                return ($"{month:00}/{year}", conf, uncertain, alternatives);
            if (day is null || day > DateTime.DaysInMonth(year.Value, month.Value)) return null;
            return ($"{day:00}/{month:00}/{year}", conf, uncertain, alternatives);
        }

        private void AbsorbColumn(string field, float colX0, float colX1, Action<IEnumerable<EcjOcrBox>, double> absorb)
        {
            if (_reader is null) return;
            var cell = EcjFormLayout.Cells[field];
            var col = new EcjCanonRect(colX0 - 6, cell.Y0, colX1 + 6, cell.Y1);
            var (x0, y0, x1, y1) = _tf.ToPage(col);
            foreach (var v in new[] { 4, 5 })
            {
                IReadOnlyList<EcjOcrBox> read;
                try { read = _reader(x0, y0, x1, y1, v); }
                catch { continue; }
                absorb(InCell(read, cell), 0.7);
            }
        }

        public string? ApplicationDate(string? exportDay)
        {
            var remarks = EcjFormLayout.Cells["Remarks"];
            var left = InCell(_boxes, remarks).Where(b => _tf.Center(b).X < 500).ToList();
            foreach (var b in left)
            {
                var t = EcjOcrTextNormalizer.ToHalfWidth(b.Text);
                if (t.Contains(',') || t.Contains("km", StringComparison.OrdinalIgnoreCase)) continue;
                var m = Regex.Match(t, @"年\s*(\d{1,2})\s*月\s*(\d{1,2})\s*日");
                if (!m.Success) continue;
                var month = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var day = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var ym = Regex.Match(t, @"20\d{2}");
                int year;
                if (ym.Success) year = int.Parse(ym.Value, CultureInfo.InvariantCulture);
                else if (DateTime.TryParseExact(exportDay ?? "", "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var e))
                    year = e.AddDays(1).AddMonths(-6).Year;
                else continue;
                if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) continue;
                return $"{day:00}/{month:00}/{year}";
            }
            return null;
        }
    }
}
