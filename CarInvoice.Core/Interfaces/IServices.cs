using CarInvoice.Core.DTOs;
using CarInvoice.Core.Entities;

namespace CarInvoice.Core.Interfaces;

/// <summary>Parses messy JDM chassis strings and suggests make/model defaults.</summary>
public interface IChassisParserService
{
    Task<ChassisParseResult> ParseAsync(string rawInput, CancellationToken ct = default);
    Task<ChassisLookupResult> ResolveLookupsAsync(string chassisCode, string? chassisNumber = null, CancellationToken ct = default);
    string Normalize(string chassisCode, string chassisNumber);
}

/// <summary>Auto-learns chassis lookups and glossary terms from completed invoices.</summary>
public interface IDictionaryLearningService
{
    Task<DictionaryLearningResult> LearnFromInvoiceAsync(
        string chassisCode,
        string make,
        string model,
        int? engineCc,
        string? bodyType,
        int? doors,
        int? seats,
        string? fuelType,
        string? engineNumber,
        string? chassisNumber,
        string? exteriorColor,
        string? historyNotes,
        string? rawSourceText,
        CancellationToken ct = default);
}

/// <summary>Result summary for dictionary self-learning.</summary>
public class DictionaryLearningResult
{
    public bool ChassisLearned { get; set; }
    public string? ChassisMessage { get; set; }
    public int GlossaryTermsAdded { get; set; }
    public string? GlossaryMessage { get; set; }

    public string? StatusMessage
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(ChassisMessage)) parts.Add(ChassisMessage);
            if (!string.IsNullOrWhiteSpace(GlossaryMessage)) parts.Add(GlossaryMessage);
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }
    }
}

/// <summary>Offline Japanese → English automotive glossary translator.</summary>
public interface IJapaneseTranslationService
{
    Task ReloadAsync(CancellationToken ct = default);
    Task<string> TranslateAsync(string text, bool keepOriginalInParentheses = true, CancellationToken ct = default);
    Task AddOrUpdateTermAsync(string japanese, string english, string category, CancellationToken ct = default);
}

/// <summary>Ingests vehicle data from offline .msg/.eml files or pasted email text (no Outlook/COM).</summary>
public interface IEmailIngestionService
{
    /// <summary>Parse a .msg or .eml file from disk.</summary>
    Task<EmailIngestionResult> ParseMessageFileAsync(string filePath, CancellationToken ct = default);

    /// <summary>Parse pasted email / auction text (select all, copy, paste from any mail client or webmail).</summary>
    Task<EmailIngestionResult> ParsePlainTextAsync(string text, CancellationToken ct = default);

    ExtractedVehicleFields ExtractFields(string text);
}

/// <summary>Excel import/export for stock sheets, invoice ledgers, and dictionary tables.</summary>
public interface IExcelService
{
    Task<List<ExtractedVehicleFields>> ImportVehiclesAsync(string filePath, CancellationToken ct = default);
    Task ExportInvoicesAsync(IEnumerable<Invoice> invoices, string filePath, CancellationToken ct = default);
    Task ExportVehiclesAsync(IEnumerable<Vehicle> vehicles, string filePath, CancellationToken ct = default);

    Task ExportChassisLookupsAsync(IEnumerable<ChassisCodeLookup> rows, string filePath, CancellationToken ct = default);
    Task<DictionaryImportResult> ImportChassisLookupsAsync(string filePath, IChassisLookupRepository repo, CancellationToken ct = default);
    Task ExportGlossaryAsync(IEnumerable<JapaneseTermGlossary> rows, string filePath, CancellationToken ct = default);
    Task<DictionaryImportResult> ImportGlossaryAsync(string filePath, IGlossaryRepository repo, CancellationToken ct = default);
    Task ExportBankProfilesAsync(IEnumerable<BankProfile> rows, string filePath, CancellationToken ct = default);
    Task<DictionaryImportResult> ImportBankProfilesAsync(string filePath, IBankProfileRepository repo, CancellationToken ct = default);
    void WriteChassisLookupSampleTemplate(string filePath);
}

/// <summary>
/// Summary for dictionary Excel upserts. Invalid rows and rows repeated inside the file are skipped and
/// listed (never thrown); rows that match something already in the database are upserted and listed too.
/// </summary>
public class DictionaryImportResult
{
    private const int MaxIssueLines = 25;
    private const int MaxExistingSamples = 10;

    public int Inserted { get; set; }

    /// <summary>Rows that matched a row already in the database and updated it.</summary>
    public int Updated { get; set; }

    /// <summary>Rows with missing required values.</summary>
    public int InvalidRows { get; set; }

    /// <summary>Later rows repeating a key that appeared earlier in the same file (first row wins).</summary>
    public int DuplicateRowsInFile { get; set; }

    /// <summary>Rows imported with a value ignored (e.g. a non-numeric engine size).</summary>
    public int Warnings { get; set; }

    public int Skipped => InvalidRows + DuplicateRowsInFile;

    /// <summary>One line per invalid / duplicate / warning row ("Row 7: ...").</summary>
    public List<string> Issues { get; } = new();

    /// <summary>Keys of rows that already existed in the database (these were updated).</summary>
    public List<string> UpdatedExisting { get; } = new();

    public bool HasIssues => Skipped > 0 || Warnings > 0 || Issues.Count > 0;

    public void AddInvalid(int row, string reason)
    {
        InvalidRows++;
        Issues.Add($"Row {row}: {reason} — skipped.");
    }

    public void AddDuplicate(int row, int firstRow, string key)
    {
        DuplicateRowsInFile++;
        Issues.Add($"Row {row}: duplicate of row {firstRow} ({key}) in this file — skipped.");
    }

    public void AddWarning(int row, string text)
    {
        Warnings++;
        Issues.Add($"Row {row}: {text}");
    }

    public string Summary
    {
        get
        {
            var text = $"Imported {Inserted} new, updated {Updated} existing";
            if (Skipped > 0)
            {
                var parts = new List<string>();
                if (InvalidRows > 0) parts.Add($"{InvalidRows} invalid");
                if (DuplicateRowsInFile > 0) parts.Add($"{DuplicateRowsInFile} duplicate in file");
                text += $", skipped {Skipped} ({string.Join(", ", parts)})";
            }
            if (Warnings > 0)
                text += $", {Warnings} warning(s)";
            return text;
        }
    }

    /// <summary>Multi-line report of everything that was skipped, ignored or already in the database.</summary>
    public string Details
    {
        get
        {
            var lines = new List<string>();
            lines.AddRange(Issues.Take(MaxIssueLines));
            if (Issues.Count > MaxIssueLines)
                lines.Add($"…and {Issues.Count - MaxIssueLines} more.");
            if (UpdatedExisting.Count > 0)
            {
                var sample = string.Join(", ", UpdatedExisting.Take(MaxExistingSamples));
                var more = UpdatedExisting.Count > MaxExistingSamples
                    ? $" …and {UpdatedExisting.Count - MaxExistingSamples} more" : string.Empty;
                lines.Add($"Already in the database (updated, not duplicated): {sample}{more}.");
            }
            return string.Join(Environment.NewLine, lines);
        }
    }
}

/// <summary>Generates Word .docx invoices from a MiniWord template.</summary>
public interface IWordInvoiceGeneratorService
{
    string EnsureDefaultTemplate(string templatesDirectory);
    /// <summary>True when <paramref name="templatePath"/> is the current MDK-style default layout.</summary>
    bool IsCurrentTemplate(string templatePath);
    Task<string> GenerateAsync(InvoiceGenerationRequest request, string templatePath, string outputDirectory, bool openAfter = false, CancellationToken ct = default);
}

/// <summary>Translates a parsed Japanese ECJ certificate into English field values.</summary>
public interface IEcjCertificateTranslator
{
    Task<EcjCertificate> TranslateAsync(EcjCertificate source, CancellationToken ct = default);
}

/// <summary>
/// Optional offline ML free-text translator (ONNX model pack under LocalAppData).
/// When unavailable, ECJ translation falls back to glossary / code tables only.
/// </summary>
public interface IEcjFreeTextTranslator
{
    bool IsAvailable { get; }
    Task<string> TranslateAsync(string japaneseText, CancellationToken ct = default);
}

/// <summary>Orchestrates PDF/image → OCR text → parse → translate for Export Certificates.</summary>
public interface IEcjCertificateService
{
    Task<EcjCertificate> ProcessOcrTextAsync(string ocrText, CancellationToken ct = default);
    Task<EcjCertificate> ProcessPdfAsync(string pdfPath, CancellationToken ct = default);
}

/// <summary>Generates English Export Certificate .docx files from a MiniWord template.</summary>
public interface IEcjCertificateGeneratorService
{
    string EnsureDefaultTemplate(string templatesDirectory);
    /// <summary>True when <paramref name="templatePath"/> is the current ZRR80 table layout.</summary>
    bool IsCurrentTemplate(string templatePath);
    Task<string> GenerateAsync(EcjCertificate certificate, string templatePath, string outputDirectory, bool openAfter = false, CancellationToken ct = default);
}

/// <summary>Application path / preference settings.</summary>
public interface IAppSettingsService
{
    string DatabasePath { get; }
    string TemplatePath { get; set; }
    string OutputFolder { get; set; }
    string BackupFolder { get; set; }
    string Currency { get; set; }

    /// <summary>MiniWord ECJ certificate template path.</summary>
    string EcjTemplatePath { get; set; }

    /// <summary>Folder for generated English ECJ .docx files.</summary>
    string EcjOutputFolder { get; set; }

    Task LoadAsync(CancellationToken ct = default);
    Task SaveAsync(CancellationToken ct = default);
}
