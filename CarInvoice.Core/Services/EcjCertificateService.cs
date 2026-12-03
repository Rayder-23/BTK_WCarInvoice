using System.Reflection;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;

namespace CarInvoice.Core.Services;

/// <summary>PDF → PDFium render → left QR → single-pass RapidOCR + label-anchored boxes → validate → translate.</summary>
public sealed class EcjCertificateService : IEcjCertificateService
{
    private static readonly PropertyInfo[] StringFields = typeof(EcjCertificate).GetProperties()
        .Where(p => p.PropertyType == typeof(string) && p.CanWrite
                    && p.Name is not (nameof(EcjCertificate.RawSourceText) or nameof(EcjCertificate.QrPayload)
                        or nameof(EcjCertificate.Note) or nameof(EcjCertificate.AuthorityLine) or nameof(EcjCertificate.TransportBranchDirector)))
        .ToArray();

    private readonly IEcjOcrService _ocr;
    private readonly IEcjCertificateTranslator _translator;

    public EcjCertificateService(IEcjOcrService ocr, IEcjCertificateTranslator translator)
    {
        _ocr = ocr;
        _translator = translator;
    }

    /// <inheritdoc />
    public async Task<EcjCertificate> ProcessOcrTextAsync(string ocrText, CancellationToken ct = default)
    {
        var parsed = ValidateParsed(EcjCertificateParser.Parse(ocrText ?? string.Empty));
        parsed.RawSourceText = ocrText ?? string.Empty;
        return await _translator.TranslateAsync(parsed, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<EcjCertificate> ProcessPdfAsync(string pdfPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pdfPath) || !File.Exists(pdfPath))
            throw new FileNotFoundException("ECJ PDF not found.", pdfPath);

        // Prefer text layer when present (already-English PDFs / digital docs).
        var text = EcjPdfImageExtractor.ExtractText(pdfPath);
        if (!string.IsNullOrWhiteSpace(text) && text.Length > 80)
            return await ProcessOcrTextAsync(text, ct).ConfigureAwait(false);

        if (!_ocr.IsJapaneseAvailable)
            throw new InvalidOperationException(_ocr.UnavailableMessage);

        var pages = EcjPdfImageExtractor.RenderPagesAtDpi(pdfPath, EcjPdfImageExtractor.DefaultDpi);
        if (pages.Count == 0)
            throw new InvalidOperationException("PDFium rendered no pages for this PDF.");

        var page = pages[0];
        var qr = EcjQrIdentityReader.TryDecode(page.PngBytes);

        var cert = new EcjCertificate();
        string rawOcr;
        if (_ocr is EcjZoneOcrService rapid)
        {
            var layout = await rapid.RecognizeLayoutAsync(page.PngBytes, ct).ConfigureAwait(false);
            rawOcr = layout.RawText;
            foreach (var (field, value) in layout.Fields)
                Set(cert, field, value);
            foreach (var (k, v) in layout.Confidence)
                cert.FieldConfidence[k] = v;
            foreach (var f in layout.NeedsReview)
                cert.NeedsReviewFields.Add(f);
            cert.ReviewWarnings.AddRange(layout.Warnings);
        }
        else
        {
            rawOcr = await _ocr.RecognizeAsync(page.PngBytes, ct).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(rawOcr))
            throw new InvalidOperationException("OCR returned no text. Check RapidOCR models and scan quality.");

        // Legacy text parser only fills fields the layout pass could not read, and only with validated values.
        var fallback = ValidateParsed(EcjCertificateParser.Parse(rawOcr));
        foreach (var p in StringFields)
        {
            if (!string.IsNullOrWhiteSpace((string?)p.GetValue(cert))) continue;
            var v = (string?)p.GetValue(fallback);
            if (string.IsNullOrWhiteSpace(v)) continue;
            p.SetValue(cert, v);
            if (v != "***") cert.NeedsReviewFields.Add(p.Name);
        }

        // When the user is the owner the form prints *** for both the user's name and address.
        if (cert.NameOfUser == "***" && string.IsNullOrWhiteSpace(cert.AddressOfUser))
            cert.AddressOfUser = "***";

        cert.PreviewImagePng = page.PngBytes;
        cert.RawSourceText = rawOcr;

        if (qr.Success)
        {
            cert.QrDecoded = true;
            cert.QrPayload = qr.Payload;
            if (Disagrees(cert.ArrangementNo, qr.ArrangementNo))
                cert.ReviewWarnings.Add($"QR arrangement '{qr.ArrangementNo}' differs from OCR '{cert.ArrangementNo}' (QR value used).");
            if (Disagrees(cert.ChassisNo, qr.ChassisNo))
                cert.ReviewWarnings.Add($"QR chassis '{qr.ChassisNo}' differs from OCR '{cert.ChassisNo}' (QR value used).");

            // QR is machine-readable and authoritative for identity.
            cert.ArrangementNo = qr.ArrangementNo;
            cert.ChassisNo = qr.ChassisNo;
            cert.NeedsReviewFields.Remove(nameof(EcjCertificate.ArrangementNo));
            cert.NeedsReviewFields.Remove(nameof(EcjCertificate.ChassisNo));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(qr.Error))
                cert.ReviewWarnings.Add($"QR not decoded: {qr.Error}");
            cert.NeedsReviewFields.Add(nameof(EcjCertificate.ArrangementNo));
            cert.NeedsReviewFields.Add(nameof(EcjCertificate.ChassisNo));
        }

        var translated = await _translator.TranslateAsync(cert, ct).ConfigureAwait(false);
        translated.PreviewImagePng ??= cert.PreviewImagePng;
        translated.QrPayload = cert.QrPayload;
        translated.QrDecoded = cert.QrDecoded;
        return translated;
    }

    /// <summary>Runs every parsed field through <see cref="EcjFieldValidator"/>; invalid values are dropped.</summary>
    private static EcjCertificate ValidateParsed(EcjCertificate parsed)
    {
        foreach (var p in StringFields)
        {
            var v = (string?)p.GetValue(parsed);
            if (string.IsNullOrWhiteSpace(v)) continue;
            var check = EcjFieldValidator.Validate(p.Name, v);
            if (check.Ok)
            {
                p.SetValue(parsed, check.Value);
            }
            else if (!EcjFieldValidator.ContainsCjk(v) && IsFreeLatinField(p.Name) && !EcjFieldValidator.LooksLikeLabel(v))
            {
                // Already-English text-layer PDFs: keep clean Latin values (e.g. "Kurashiki 330 Sa 9882", "Sanyo Kogyo Co., Ltd.").
            }
            else
            {
                p.SetValue(parsed, string.Empty);
                if (!string.IsNullOrWhiteSpace(v))
                    parsed.ReviewWarnings.Add($"{p.Name}: discarded unreadable text '{Trim(v)}'.");
                parsed.NeedsReviewFields.Add(p.Name);
            }
        }
        return parsed;
    }

    private static bool IsFreeLatinField(string name) => name is nameof(EcjCertificate.RegistrationNo)
        or nameof(EcjCertificate.NameOfOwner) or nameof(EcjCertificate.NameOfUser)
        or nameof(EcjCertificate.AddressOfOwner) or nameof(EcjCertificate.AddressOfUser)
        or nameof(EcjCertificate.LocalityOfPrincipalAbode) or nameof(EcjCertificate.MakerTrademark)
        or nameof(EcjCertificate.TypeOfBody) or nameof(EcjCertificate.ClassificationOfVehicle)
        or nameof(EcjCertificate.Use) or nameof(EcjCertificate.Purpose) or nameof(EcjCertificate.ClassificationOfFuel)
        or nameof(EcjCertificate.DateOfRegistration) or nameof(EcjCertificate.FirstRegDate)
        or nameof(EcjCertificate.ExportScheduledDay) or nameof(EcjCertificate.IssueDate);

    private static void Set(EcjCertificate cert, string field, string value)
    {
        var p = typeof(EcjCertificate).GetProperty(field);
        if (p is not null && p.PropertyType == typeof(string) && p.CanWrite)
            p.SetValue(cert, value);
    }

    private static string Trim(string s) => s.Length > 40 ? s[..40] + "…" : s;

    /// <summary>OCR that is merely truncated (a substring of the QR value) is not a real conflict.</summary>
    private static bool Disagrees(string? ocr, string? qr)
    {
        var a = NormalizeId(ocr).Replace("-", "");
        var b = NormalizeId(qr).Replace("-", "");
        return a.Length > 0 && b.Length > 0 && !b.Contains(a, StringComparison.Ordinal) && !a.Contains(b, StringComparison.Ordinal)
               && EcjFormLayout.Levenshtein(a, b) > 2;
    }

    private static string NormalizeId(string? s)
        => (s ?? string.Empty).Trim().ToUpperInvariant();
}
