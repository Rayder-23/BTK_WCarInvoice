using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;

namespace CarInvoice.Core.Services;

/// <summary>
/// Offline ECJ translator: deterministic code tables, exact glossary overrides, hierarchical address
/// romanization and Kawazu name romanization. Nothing Japanese is allowed through (see GuardAgainstUntranslated).
/// </summary>
public sealed class EcjCertificateTranslator : IEcjCertificateTranslator
{
    private readonly IJapaneseTranslationService _glossary;
    private readonly IEcjFreeTextTranslator _freeText;
    private readonly EcjNameRomanizer _names = new();

    public EcjCertificateTranslator(IJapaneseTranslationService glossary, IEcjFreeTextTranslator freeText)
    {
        _glossary = glossary;
        _freeText = freeText;
    }

    /// <inheritdoc />
    public async Task<EcjCertificate> TranslateAsync(EcjCertificate source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var dst = Clone(source);

        dst.CertificateNo = DigitsOnly(source.CertificateNo);
        dst.ArrangementNo = AlnumId(source.ArrangementNo);
        dst.ChassisNo = NormalizeChassis(source.ChassisNo);
        dst.RegistrationNo = EcjPlateRomanizer.Romanize(source.RegistrationNo);

        dst.DateOfRegistration = JapaneseEraConverter.Convert(source.DateOfRegistration);
        dst.FirstRegDate = JapaneseEraConverter.Convert(source.FirstRegDate);
        dst.ExportScheduledDay = JapaneseEraConverter.Convert(source.ExportScheduledDay);
        dst.IssueDate = JapaneseEraConverter.Convert(source.IssueDate);

        dst.MakerTrademark = await TranslateTokenAsync(source.MakerTrademark, ct);
        // Fill maker from model code when missing: [296] → Honda
        if (string.IsNullOrWhiteSpace(dst.MakerTrademark))
        {
            var code = Regex.Match(source.Model ?? string.Empty, @"\[(\d{2,4})\]");
            if (code.Success)
                dst.MakerTrademark = EcjCodeTables.ResolveMakerByCode(code.Groups[1].Value);
        }
        dst.Model = NormalizeModel(source.Model);
        dst.EngineModel = source.EngineModel.Trim().ToUpperInvariant();

        dst.ClassificationOfVehicle = await TranslateTokenAsync(source.ClassificationOfVehicle, ct);
        dst.Use = await TranslateTokenAsync(source.Use, ct);
        dst.Purpose = await TranslateTokenAsync(source.Purpose, ct);
        dst.TypeOfBody = FormatBody(await TranslateTokenAsync(source.TypeOfBody, ct));
        dst.ClassificationOfFuel = await TranslateTokenAsync(source.ClassificationOfFuel, ct);

        dst.FixedNumber = FormatPersons(source.FixedNumber);
        dst.MaximCarry = FormatKg(source.MaximCarry, allowDash: true);
        dst.Weight = FormatKg(source.Weight);
        dst.GrossWeight = FormatKg(source.GrossWeight);
        dst.FfWeight = FormatKg(source.FfWeight, allowDash: true);
        dst.FrWeight = FormatKg(source.FrWeight, allowDash: true);
        dst.RfWeight = FormatKg(source.RfWeight, allowDash: true);
        dst.RrWeight = FormatKg(source.RrWeight, allowDash: true);

        dst.EngineCapacity = FormatEngineCapacity(source.EngineCapacity);
        dst.Length = FormatCm(source.Length);
        dst.Width = FormatCm(source.Width);
        dst.Height = FormatCm(source.Height);
        dst.SpecificationNo = DigitsOnly(source.SpecificationNo);
        dst.ClassificationNo = DigitsOnly(source.ClassificationNo);

        (dst.NameOfOwner, var ownerReview) = await TranslatePartyAsync(source.NameOfOwner, ct);
        if (ownerReview) dst.NeedsReviewFields.Add(nameof(EcjCertificate.NameOfOwner));

        (dst.NameOfUser, var userReview) = await TranslatePartyAsync(source.NameOfUser, ct);
        if (userReview) dst.NeedsReviewFields.Add(nameof(EcjCertificate.NameOfUser));

        dst.AddressOfOwner = await TranslateAddressAsync(source.AddressOfOwner, ct);
        dst.AddressOfUser = await TranslateAddressAsync(source.AddressOfUser, ct);
        dst.LocalityOfPrincipalAbode = await TranslateAddressAsync(source.LocalityOfPrincipalAbode, ct);

        var branchHint = source.TransportBranchDirector + " " + source.Note + " " + source.RawSourceText;
        dst.Note = string.IsNullOrWhiteSpace(source.Note)
            ? EcjCodeTables.BuildNoteForBranch(branchHint)
            : source.Note;
        dst.AuthorityLine = string.IsNullOrWhiteSpace(source.AuthorityLine)
            ? EcjCodeTables.DefaultAuthorityLine
            : source.AuthorityLine;
        dst.TransportBranchDirector = string.IsNullOrWhiteSpace(source.TransportBranchDirector)
            ? EcjCodeTables.DefaultTransportBranchDirector
            : source.TransportBranchDirector;

        if (dst.MakerTrademark.Equals("Toyota", StringComparison.OrdinalIgnoreCase))
            dst.MakerTrademark = "TOYOTA";

        GuardAgainstUntranslated(dst);
        return dst;
    }

    private static string AlnumId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToUpperInvariant(ch));
            else if (ch is >= '０' and <= '９') sb.Append((char)('0' + (ch - '０')));
        }
        return sb.Length > 0 ? sb.ToString() : raw.Trim();
    }

    private async Task<string> TranslateTokenAsync(string? text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "***")
            return text?.Trim() ?? string.Empty;

        var t = text.Trim();
        // Body with code: ステーションワゴン [003]
        var codeMatch = Regex.Match(t, @"^(?<name>.+?)\s*\[(?<code>\d{3})\]\s*$");
        var codeSuffix = string.Empty;
        if (codeMatch.Success)
        {
            t = codeMatch.Groups["name"].Value.Trim();
            codeSuffix = $" [{codeMatch.Groups["code"].Value}]";
        }

        foreach (var (jp, en) in EcjCodeTables.Terms)
        {
            if (t.Equals(jp, StringComparison.Ordinal) || t.Equals(en, StringComparison.OrdinalIgnoreCase))
                return en + codeSuffix;
        }

        var viaGlossary = await _glossary.TranslateAsync(t, keepOriginalInParentheses: false, ct);
        if (!string.IsNullOrWhiteSpace(viaGlossary) && viaGlossary != t && !ContainsJapanese(viaGlossary))
            return viaGlossary + codeSuffix;

        return t + codeSuffix;
    }

    /// <summary>
    /// Returns the glossary English only when a user-confirmed term matches the whole text
    /// (substring replacement would scramble Japanese word order, e.g. company suffixes).
    /// </summary>
    private async Task<string?> ExactGlossaryAsync(string text, CancellationToken ct)
    {
        var plain = await _glossary.TranslateAsync(text, keepOriginalInParentheses: false, ct);
        if (string.IsNullOrWhiteSpace(plain) || ContainsJapanese(plain) || string.Equals(plain, text, StringComparison.Ordinal))
            return null;
        // A single whole-text hit renders as "English (原文...)"; several partial hits render as "A (x)B (y)".
        var annotated = await _glossary.TranslateAsync(text, keepOriginalInParentheses: true, ct);
        return annotated is not null && annotated.StartsWith(plain + " (", StringComparison.Ordinal)
            ? CollapseSpaces(plain)
            : null;
    }

    /// <summary>Glossary (user-confirmed) exact hit first, then offline company/person romanization.</summary>
    private async Task<(string English, bool NeedsReview)> TranslatePartyAsync(string? text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return (string.Empty, false);
        var t = EcjFieldValidator.Clean(text);
        if (t == "***") return ("***", false);
        if (!ContainsJapanese(t)) return (t, EcjNameRomanizer.LooksLikePersonalName(t));

        var exact = await ExactGlossaryAsync(t, ct);
        if (exact is not null)
            return (exact, false);

        var (romanized, review) = await _names.RomanizePersonOrCompanyAsync(t, ct);
        return (romanized, review || EcjNameRomanizer.LooksLikePersonalName(romanized));
    }

    private async Task<string> TranslateAddressAsync(string? text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var t = EcjFieldValidator.Clean(text);
        if (t == "***") return "***";
        if (!ContainsJapanese(t)) return t;

        // Glossary (user-confirmed) full-address overrides first.
        var exact = await ExactGlossaryAsync(t, ct);
        if (exact is not null)
            return exact;

        return EcjAddressTranslator.ToEnglish(ToAsciiDigits(t));
    }

    /// <summary>
    /// Final safety net: no Japanese may reach the review boxes or the Word file. Any field still
    /// containing CJK is cleared, flagged for review, and its source text is reported in a warning.
    /// </summary>
    private static void GuardAgainstUntranslated(EcjCertificate dst)
    {
        foreach (var p in typeof(EcjCertificate).GetProperties())
        {
            if (p.PropertyType != typeof(string) || !p.CanWrite) continue;
            if (p.Name is nameof(EcjCertificate.RawSourceText) or nameof(EcjCertificate.QrPayload)) continue;
            var v = (string?)p.GetValue(dst);
            if (string.IsNullOrEmpty(v) || !ContainsJapanese(v)) continue;
            p.SetValue(dst, string.Empty);
            dst.NeedsReviewFields.Add(p.Name);
            dst.ReviewWarnings.Add($"{p.Name}: could not translate '{v}' — please enter the English value.");
        }
    }

    private static string FormatBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        var m = Regex.Match(body.Trim(), @"^(?<name>.+?)(?:\s*\[(?<code>\d{3})\])?$");
        if (!m.Success) return body.Trim();
        var name = m.Groups["name"].Value.Trim();
        // English samples use "Station wagon [003]" / "Station Wagon [003]"
        if (name.Equals("Station wagon", StringComparison.OrdinalIgnoreCase))
            name = "Station Wagon";
        var code = m.Groups["code"].Success ? $" [{m.Groups["code"].Value}]" : string.Empty;
        // Preserve code from original if name already had it stripped above
        if (string.IsNullOrEmpty(code))
        {
            var c2 = Regex.Match(body, @"\[(\d{3})\]");
            if (c2.Success) code = $" [{c2.Groups[1].Value}]";
        }
        return name + code;
    }

    private static string FormatPersons(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var m = Regex.Match(raw, @"(\d+)");
        return m.Success ? $"{m.Groups[1].Value} persons" : raw.Trim();
    }

    private static string FormatKg(string? raw, bool allowDash = false)
    {
        if (string.IsNullOrWhiteSpace(raw)) return allowDash ? "- kg" : string.Empty;
        var t = raw.Trim();
        if (t is "-" or "－" or "―" or "−" || t.StartsWith('-') || t.StartsWith('－'))
            return "- kg";
        var m = Regex.Match(t.Replace(",", ""), @"(\d+)");
        if (!m.Success) return allowDash ? "- kg" : t;
        var n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return $"{n:N0} kg".Replace(",", ",", StringComparison.Ordinal);
    }

    private static string FormatCm(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var m = Regex.Match(raw.Replace(",", ""), @"(\d+)");
        return m.Success ? $"{m.Groups[1].Value} cm" : raw.Trim();
    }

    private static string FormatEngineCapacity(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var t = raw.Trim();
        // 1.99 L / 1990cc / 1.99
        var liters = Regex.Match(t, @"(\d+\.\d+)\s*L?", RegexOptions.IgnoreCase);
        if (liters.Success)
            return $"{liters.Groups[1].Value} L";
        var cc = Regex.Match(t.Replace(",", ""), @"(\d{3,4})\s*(?:cc|CC)?");
        if (cc.Success && int.TryParse(cc.Groups[1].Value, out var n) && n >= 500)
            return $"{(n / 1000.0):0.00} L".Replace(',', '.');
        return t;
    }

    private static string NormalizeChassis(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return raw.Trim().Replace('－', '-').Replace('−', '-').ToUpperInvariant();
    }

    private static string NormalizeModel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var t = raw.Trim().Replace('－', '-');
        // Ensure [code] prefix style when both present
        return CollapseSpaces(t);
    }

    private static string DigitsOnly(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var ch in raw)
        {
            if (char.IsDigit(ch)) sb.Append(ch);
            else if (ch is >= '０' and <= '９') sb.Append((char)('0' + (ch - '０')));
        }
        return sb.Length > 0 ? sb.ToString() : raw.Trim();
    }

    private static string ToAsciiDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is >= '０' and <= '９') sb.Append((char)('0' + (ch - '０')));
            else if (ch == '－' || ch == '−') sb.Append('-');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    private static bool ContainsJapanese(string text)
        => EcjFieldValidator.ContainsCjk(text);

    private static string CollapseSpaces(string s)
        => Regex.Replace(s, @"\s+", " ").Trim();

    private static EcjCertificate Clone(EcjCertificate s) => new()
    {
        CertificateNo = s.CertificateNo,
        ArrangementNo = s.ArrangementNo,
        RegistrationNo = s.RegistrationNo,
        DateOfRegistration = s.DateOfRegistration,
        FirstRegDate = s.FirstRegDate,
        ChassisNo = s.ChassisNo,
        MakerTrademark = s.MakerTrademark,
        Model = s.Model,
        EngineModel = s.EngineModel,
        NameOfUser = s.NameOfUser,
        AddressOfUser = s.AddressOfUser,
        NameOfOwner = s.NameOfOwner,
        AddressOfOwner = s.AddressOfOwner,
        LocalityOfPrincipalAbode = s.LocalityOfPrincipalAbode,
        ClassificationOfVehicle = s.ClassificationOfVehicle,
        Use = s.Use,
        Purpose = s.Purpose,
        TypeOfBody = s.TypeOfBody,
        FixedNumber = s.FixedNumber,
        MaximCarry = s.MaximCarry,
        Weight = s.Weight,
        GrossWeight = s.GrossWeight,
        EngineCapacity = s.EngineCapacity,
        ClassificationOfFuel = s.ClassificationOfFuel,
        SpecificationNo = s.SpecificationNo,
        ClassificationNo = s.ClassificationNo,
        Length = s.Length,
        Width = s.Width,
        Height = s.Height,
        FfWeight = s.FfWeight,
        FrWeight = s.FrWeight,
        RfWeight = s.RfWeight,
        RrWeight = s.RrWeight,
        ExportScheduledDay = s.ExportScheduledDay,
        Note = s.Note,
        IssueDate = s.IssueDate,
        AuthorityLine = s.AuthorityLine,
        TransportBranchDirector = s.TransportBranchDirector,
        RawSourceText = s.RawSourceText,
        QrPayload = s.QrPayload,
        QrDecoded = s.QrDecoded,
        PreviewImagePng = s.PreviewImagePng,
        NeedsReviewFields = new HashSet<string>(s.NeedsReviewFields, StringComparer.OrdinalIgnoreCase),
        ReviewWarnings = new List<string>(s.ReviewWarnings),
        FieldConfidence = new Dictionary<string, float>(s.FieldConfidence, StringComparer.OrdinalIgnoreCase),
    };
}
