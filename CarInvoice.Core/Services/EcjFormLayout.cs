using System.Text;
using CarInvoice.Core.DTOs;

namespace CarInvoice.Core.Services;

/// <summary>Axis-aligned rectangle in canonical form units.</summary>
public readonly record struct EcjCanonRect(float X0, float Y0, float X1, float Y1)
{
    public bool Contains(float x, float y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
}

/// <summary>
/// Canonical geometry of the MLIT 輸出予定届出証明書 (Export Certificate) form.
/// Units are "canonical form units": page width = 1024 (A4 landscape, ~723 high).
/// Values were measured on 300 DPI renders of the bilingual JP/EN form and are mapped
/// to each scan via printed-label anchors (<see cref="FitTransform"/>).
/// </summary>
public static class EcjFormLayout
{
    public const float CanonicalWidth = 1024f;

    /// <summary>A printed form label used to register the scan onto the canonical layout.</summary>
    public sealed record Anchor(string Name, float X, float Y, params string[] Keys);

    /// <summary>Printed bilingual labels (normalized: lower-case, no spaces/punctuation) and their canonical centers.</summary>
    public static readonly IReadOnlyList<Anchor> Anchors = new Anchor[]
    {
        new("Title", 332, 31, "輸出予定届出証明書", "予定届出証明"),
        new("RegNoJp", 111, 83, "自動車登録番号"),
        new("RegNoEn", 197, 83, "registrationno"),
        new("RegDateJp", 308, 83, "登録年月日"),
        new("RegDateEn", 390, 84, "registrationdate"),
        new("FirstRegJp", 475, 83, "初度登録年月", "初度登録"),
        new("FirstRegEn", 557, 84, "firstregdate", "firstreg"),
        new("SerialEn", 834, 85, "makersserialnumber", "serialnumber"),
        new("TrademarkEn", 334, 127, "trademarkofthemaker", "trademark"),
        new("EngineModelEn", 907, 129, "enginemodel"),
        new("OwnerNameJp", 91, 171, "所有者の氏名又は名称", "所有者の氏名"),
        new("OwnerNameEn", 91, 185, "nameofowner"),
        new("OwnerAddrEn", 91, 215, "addressofowner"),
        new("UserNameJp", 91, 228, "使用者の氏名又は名称", "使用者の氏名"),
        new("UserNameEn", 90, 243, "nameofuser"),
        new("UserAddrEn", 91, 274, "addressofuser"),
        new("LocalityJp", 90, 288, "使用の本拠の位置", "本拠の位置"),
        new("ClassJp", 91, 318, "自動車の種別"),
        new("ClassEn", 91, 333, "classificationofvehicle"),
        new("BodyJp", 396, 317, "車体の形状"),
        new("BodyEn", 394, 333, "typeofbody"),
        new("SeatsJp", 552, 318, "乗車定員"),
        new("SeatsEn", 550, 334, "fixednumber"),
        new("MaxCarryJp", 668, 318, "最大積載量"),
        new("MaxCarryEn", 667, 334, "maximcarry"),
        new("WeightJp", 783, 318, "車両重量"),
        new("GrossJp", 904, 319, "車両総重量"),
        new("GrossEn", 904, 334, "gweight"),
        new("DisplJp", 91, 375, "総排気量又は定格出力", "総排気量"),
        new("FuelJp", 248, 375, "燃料の種別"),
        new("SpecJp", 386, 376, "型式指定番号"),
        new("ClsNoJp", 464, 376, "類別区分番号"),
        new("FfJp", 765, 376, "前前軸重"),
        new("RrJp", 947, 377, "後後軸重"),
        new("DisplEn", 91, 391, "enginecapacity"),
        new("FuelEn", 248, 391, "classificationoffuel"),
        new("SpecEn", 384, 392, "specificationno"),
        new("ClsNoEn", 463, 392, "classificationno"),
        new("LengthEn", 551, 391, "length"),
        new("WidthEn", 634, 391, "width"),
        new("HeightEn", 701, 392, "height"),
        new("FrEn", 825, 392, "frweight"),
        new("RfEn", 886, 392, "rfweight"),
        new("ExportJp", 64, 434, "輸出予定日"),
        new("ExportEn", 140, 450, "exportscheduledday", "exportscheduled"),
        new("Remarks", 51, 461, "備考"),
        new("DirectorEn", 501, 663, "directorgeneralofthedistricttransportbureauor"),
        new("MinistryEn", 523, 680, "ministryoflandinfrastructure", "ministryofland"),
    };

    /// <summary>Value cells (canonical units) keyed by field / cell name.</summary>
    public static readonly IReadOnlyDictionary<string, EcjCanonRect> Cells = new Dictionary<string, EcjCanonRect>(StringComparer.OrdinalIgnoreCase)
    {
        ["CertificateNo"] = new(75, 30, 190, 52),
        ["ArrangementNo"] = new(25, 52, 300, 74),
        ["RegistrationNo"] = new(25, 96, 262, 122),
        ["DateOfRegistration.Era"] = new(265, 86, 445, 101),
        ["DateOfRegistration"] = new(265, 101, 445, 122),
        ["FirstRegDate.Era"] = new(445, 86, 605, 101),
        ["FirstRegDate"] = new(445, 101, 605, 122),
        ["ChassisNo"] = new(605, 96, 985, 122),
        ["MakerTrademark"] = new(25, 140, 300, 166),
        ["Model"] = new(440, 140, 775, 166),
        ["EngineModel"] = new(780, 141, 985, 170),
        ["NameOfOwner"] = new(150, 172, 985, 195),
        ["AddressOfOwner"] = new(150, 201, 985, 224),
        ["NameOfUser"] = new(150, 230, 985, 253),
        ["AddressOfUser"] = new(150, 259, 985, 282),
        ["LocalityOfPrincipalAbode"] = new(150, 288, 985, 312),
        ["ClassificationOfVehicle"] = new(25, 345, 140, 368),
        ["Use"] = new(140, 345, 192, 368),
        ["Purpose"] = new(192, 345, 282, 368),
        ["TypeOfBody"] = new(282, 345, 515, 368),
        ["FixedNumber"] = new(515, 345, 615, 368),
        ["MaximCarry"] = new(615, 345, 740, 368),
        ["Weight"] = new(740, 345, 845, 368),
        ["GrossWeight"] = new(845, 345, 992, 368),
        ["CapacityAndFuel"] = new(25, 400, 350, 427),
        ["SpecificationNo"] = new(350, 400, 432, 427),
        ["ClassificationNo"] = new(432, 400, 507, 427),
        ["Length"] = new(507, 400, 615, 427),
        ["Width"] = new(615, 400, 682, 427),
        ["Height"] = new(682, 400, 738, 427),
        ["FfWeight"] = new(738, 400, 800, 427),
        ["FrWeight"] = new(800, 400, 860, 427),
        ["RfWeight"] = new(860, 400, 920, 427),
        ["RrWeight"] = new(920, 400, 992, 427),
        ["ExportScheduledDay.Era"] = new(265, 423, 470, 438),
        ["ExportScheduledDay"] = new(265, 437, 470, 459),
        ["Remarks"] = new(25, 465, 990, 645),
        ["IssueDate.Era"] = new(225, 645, 390, 661),
        ["IssueDate"] = new(225, 660, 390, 679),
        ["Director"] = new(830, 660, 990, 684),
    };

    /// <summary>Western-digit date column layout: x-ranges (canonical) for the month and day digits.</summary>
    public sealed record DateColumns(float MonthX0, float MonthX1, float DayX0, float DayX1, bool HasDay);

    public static readonly IReadOnlyDictionary<string, DateColumns> DateCells = new Dictionary<string, DateColumns>(StringComparer.OrdinalIgnoreCase)
    {
        ["DateOfRegistration"] = new(342, 380, 384, 424, true),
        ["FirstRegDate"] = new(528, 571, 0, 0, false),
        ["ExportScheduledDay"] = new(347, 389, 395, 444, true),
        ["IssueDate"] = new(288, 324, 328, 369, true),
    };

    /// <summary>Normalizes label/OCR text for anchor matching.</summary>
    public static string Key(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in EcjOcrTextNormalizer.ToHalfWidth(text))
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Fits an independent scale + offset per axis mapping canonical units to page pixels,
    /// using printed form labels found among the OCR boxes.
    /// </summary>
    public static EcjFormTransform FitTransform(IReadOnlyList<EcjOcrBox> boxes, int pageWidth, int pageHeight, out int matched)
    {
        var nominal = pageWidth / CanonicalWidth;
        var pairs = new List<(float Cx, float Cy, float Px, float Py)>();
        foreach (var anchor in Anchors)
        {
            EcjOcrBox? best = null;
            var bestDist = float.MaxValue;
            foreach (var b in boxes)
            {
                var k = Key(b.Text);
                if (k.Length == 0) continue;
                if (!anchor.Keys.Any(key => k.Contains(Key(key), StringComparison.Ordinal) || Similar(k, Key(key))))
                    continue;
                var dx = b.CenterX / nominal - anchor.X;
                var dy = b.CenterY / nominal - anchor.Y;
                var dist = MathF.Sqrt(dx * dx + dy * dy);
                if (dist < 90 && dist < bestDist)
                {
                    best = b;
                    bestDist = dist;
                }
            }
            if (best is not null)
                pairs.Add((anchor.X, anchor.Y, best.CenterX, best.CenterY));
        }

        matched = pairs.Count;
        if (pairs.Count == 0)
            return new EcjFormTransform(nominal, 0, nominal, 0);

        // Robust: fit, drop worst residuals, refit.
        var (sx, tx) = FitAxis(pairs.Select(p => (p.Cx, p.Px)).ToList(), nominal);
        var (sy, ty) = FitAxis(pairs.Select(p => (p.Cy, p.Py)).ToList(), nominal);
        var filtered = pairs
            .Where(p => MathF.Abs(sx * p.Cx + tx - p.Px) < 6 * nominal && MathF.Abs(sy * p.Cy + ty - p.Py) < 6 * nominal)
            .ToList();
        if (filtered.Count >= 3)
        {
            (sx, tx) = FitAxis(filtered.Select(p => (p.Cx, p.Px)).ToList(), nominal);
            (sy, ty) = FitAxis(filtered.Select(p => (p.Cy, p.Py)).ToList(), nominal);
            matched = filtered.Count;
        }
        return new EcjFormTransform(sx, tx, sy, ty);
    }

    private static (float Scale, float Offset) FitAxis(List<(float C, float P)> pts, float nominal)
    {
        if (pts.Count < 3 || pts.Max(p => p.C) - pts.Min(p => p.C) < 100)
        {
            // Translation only.
            var offs = pts.Select(p => p.P - nominal * p.C).OrderBy(v => v).ToList();
            return (nominal, offs[offs.Count / 2]);
        }
        double n = pts.Count, sc = 0, sp = 0, scc = 0, scp = 0;
        foreach (var (c, p) in pts)
        {
            sc += c; sp += p; scc += c * c; scp += c * p;
        }
        var denom = n * scc - sc * sc;
        if (Math.Abs(denom) < 1e-6) return (nominal, (float)((sp - nominal * sc) / n));
        var scale = (n * scp - sc * sp) / denom;
        // Guard against wild fits (scans are near 300 DPI already).
        if (scale < nominal * 0.85 || scale > nominal * 1.15)
        {
            var offs = pts.Select(p => p.P - nominal * p.C).OrderBy(v => v).ToList();
            return (nominal, offs[offs.Count / 2]);
        }
        var offset = (sp - scale * sc) / n;
        return ((float)scale, (float)offset);
    }

    private static bool Similar(string a, string b)
    {
        if (b.Length < 6 || Math.Abs(a.Length - b.Length) > 3) return false;
        return Levenshtein(a, b) <= Math.Max(1, b.Length / 6);
    }

    internal static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}

/// <summary>Per-axis affine map between canonical form units and page pixels.</summary>
public readonly record struct EcjFormTransform(float ScaleX, float OffsetX, float ScaleY, float OffsetY)
{
    public (float X, float Y) ToPage(float cx, float cy) => (ScaleX * cx + OffsetX, ScaleY * cy + OffsetY);
    public (float X, float Y) ToCanon(float px, float py) => ((px - OffsetX) / ScaleX, (py - OffsetY) / ScaleY);

    public (float X0, float Y0, float X1, float Y1) ToPage(EcjCanonRect r)
    {
        var (x0, y0) = ToPage(r.X0, r.Y0);
        var (x1, y1) = ToPage(r.X1, r.Y1);
        return (x0, y0, x1, y1);
    }

    /// <summary>Box center in canonical units.</summary>
    public (float X, float Y) Center(EcjOcrBox b) => ToCanon(b.CenterX, b.CenterY);
}
