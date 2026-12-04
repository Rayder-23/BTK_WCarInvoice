using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using MiniSoftware;

namespace CarInvoice.Core.Services;

/// <summary>
/// Generates MDK-style export invoice .docx files from a MiniWord template
/// (general invoice layout shipped as DefaultInvoiceTemplate.docx).
/// </summary>
public sealed class WordInvoiceGeneratorService : IWordInvoiceGeneratorService
{
    public const string TemplateFileName = "DefaultInvoiceTemplate.docx";

    /// <inheritdoc />
    public string EnsureDefaultTemplate(string templatesDirectory)
    {
        Directory.CreateDirectory(templatesDirectory);
        var path = Path.Combine(templatesDirectory, TemplateFileName);
        if (File.Exists(path) && TemplateLooksCurrent(path))
            return path;

        // Prefer the shipped MDK invoice layout over the flat XML fallback.
        foreach (var candidate in EnumerateShippedTemplateCandidates(path))
        {
            if (string.Equals(candidate, path, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!File.Exists(candidate) || !TemplateLooksCurrent(candidate))
                continue;
            File.Copy(candidate, path, overwrite: true);
            return path;
        }

        CreatePlaceholderTemplate(path);
        return path;
    }

    private static IEnumerable<string> EnumerateShippedTemplateCandidates(string destinationPath)
    {
        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, "Templates", TemplateFileName);

        // Walk up from bin/ to find CarInvoice.Desktop/Templates during tests / local builds.
        for (var dir = new DirectoryInfo(baseDir); dir is not null; dir = dir.Parent)
        {
            yield return Path.Combine(dir.FullName, "Templates", TemplateFileName);
            yield return Path.Combine(dir.FullName, "CarInvoice.Desktop", "Templates", TemplateFileName);
        }

        var parent = Directory.GetParent(Path.GetDirectoryName(destinationPath) ?? string.Empty)?.FullName;
        if (!string.IsNullOrEmpty(parent))
            yield return Path.Combine(parent, "Templates", TemplateFileName);
    }

    /// <inheritdoc />
    public bool IsCurrentTemplate(string templatePath)
        => !string.IsNullOrWhiteSpace(templatePath)
           && File.Exists(templatePath)
           && TemplateLooksCurrent(templatePath);

    private static bool TemplateLooksCurrent(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("word/document.xml");
            if (entry is null) return false;
            using var stream = entry.Open();
            using var reader = new StreamReader(stream);
            var xml = reader.ReadToEnd();
            // Require the MDK table layout + logo/signature drawings.
            // Older ElementTree-rewritten templates kept tags but stripped w:drawing/w:pict.
            return xml.Contains("<w:tbl", StringComparison.Ordinal)
                   && xml.Contains("{{InvoiceNo}}", StringComparison.Ordinal)
                   && xml.Contains("{{CandF}}", StringComparison.Ordinal)
                   && xml.Contains("{{ConsigneeName}}", StringComparison.Ordinal)
                   && xml.Contains("{{StockNo}}", StringComparison.Ordinal)
                   && xml.Contains("{{Chassis}}", StringComparison.Ordinal)
                   && xml.Contains("{{Currency}}", StringComparison.Ordinal)
                   && xml.Contains("{{MoneyPrefix}}", StringComparison.Ordinal)
                   && xml.Contains("{{TotalAmount}}", StringComparison.Ordinal)
                   && xml.Contains("w:drawing", StringComparison.Ordinal)
                   && xml.Contains("w:pict", StringComparison.Ordinal)
                   && xml.Contains("r:embed", StringComparison.Ordinal)
                   && !xml.Contains("TOTAL USD", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public Task<string> GenerateAsync(
        InvoiceGenerationRequest request,
        string templatePath,
        string outputDirectory,
        bool openAfter = false,
        CancellationToken ct = default)
    {
        if (!File.Exists(templatePath))
            templatePath = EnsureDefaultTemplate(Path.GetDirectoryName(templatePath) ?? "Templates");

        Directory.CreateDirectory(outputDirectory);
        var chassisLabel = $"{request.ChassisCode}-{request.ChassisNumber}".Trim('-');
        var fileBase = string.IsNullOrWhiteSpace(chassisLabel) || chassisLabel == "-"
            ? string.Join("_", request.InvoiceNumber.Split(Path.GetInvalidFileNameChars()))
            : string.Join("_", $"{chassisLabel}-INV".Split(Path.GetInvalidFileNameChars()));
        var outputPath = Path.Combine(outputDirectory, $"{fileBase}.docx");
        if (File.Exists(outputPath))
            outputPath = Path.Combine(outputDirectory, $"{fileBase}_{DateTime.Now:yyyyMMdd_HHmmss}.docx");

        var price = request.PriceAmount > 0 ? request.PriceAmount : request.SalePrice;
        var total = request.TotalAmount > 0 ? request.TotalAmount : price;
        var currency = CurrencySymbols.Normalize(request.Currency);
        // MDK form shows "MAKE – MODEL" (e.g. HONDA – VEZEL, NISSAN – CARAVAN).
        var maker = string.Join(" – ", new[] { request.Make, request.Model }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()));
        var odometer = $"{request.Mileage:N0} {request.MileageUnit}".Replace(",", "");
        var unladen = request.UnladenWeightKg is > 0
            ? $"{request.UnladenWeightKg.Value} KG"
            : string.Empty;

        var values = new Dictionary<string, object>
        {
            // Header & buyer
            ["InvoiceNo"] = request.InvoiceNumber,
            ["InvoiceNumber"] = request.InvoiceNumber,
            ["InvoiceDate"] = FormatInvoiceDate(request.InvoiceDate),
            ["Port"] = request.DestinationPort ?? string.Empty,
            ["Country"] = request.DestinationCountry ?? string.Empty,
            ["CustomerName"] = request.CustomerName,
            ["CustomerAddress"] = request.CustomerAddress,
            ["CustomerPhone"] = request.CustomerPhone,
            ["CustomerEmail"] = request.CustomerEmail,
            ["CompanyName"] = request.CompanyName ?? string.Empty,
            ["ConsigneeName"] = string.IsNullOrWhiteSpace(request.ConsigneeName) ? request.CustomerName : request.ConsigneeName,
            ["ConsigneeAddress"] = string.IsNullOrWhiteSpace(request.ConsigneeAddress) ? request.CustomerAddress : request.ConsigneeAddress,

            // Vehicle row 1
            ["StockNo"] = request.StockNumber ?? string.Empty,
            ["Maker"] = maker,
            ["Make"] = request.Make,
            ["Model"] = request.Model,
            ["Chassis"] = chassisLabel,
            ["ChassisCode"] = request.ChassisCode,
            ["ChassisNumber"] = request.ChassisNumber,
            ["CC"] = request.EngineCc?.ToString() ?? string.Empty,
            ["EngineCc"] = request.EngineCc?.ToString() ?? string.Empty,
            ["Color"] = request.Color ?? string.Empty,
            ["Year"] = request.Year.ToString(),
            ["Odometer"] = odometer,
            ["Mileage"] = odometer,
            ["Door"] = request.Doors?.ToString() ?? string.Empty,

            // Vehicle row 2
            ["Condition"] = request.Condition,
            ["Steering"] = request.Steering,
            ["EngineNo"] = string.IsNullOrWhiteSpace(request.EngineNumber) ? "-" : request.EngineNumber,
            ["EngineNumber"] = string.IsNullOrWhiteSpace(request.EngineNumber) ? "-" : request.EngineNumber,
            ["Seat"] = request.Seats?.ToString() ?? string.Empty,
            ["Body"] = request.BodyType ?? string.Empty,
            ["Fuel"] = request.FuelType,
            ["FuelType"] = request.FuelType,
            ["UnladenWeight"] = unladen,
            // C & F cell is amount-only (e.g. "6,500"); currency sits on the TOTAL line.
            ["CandF"] = FormatAmount(price),
            ["TradeTerm"] = request.TradeTerm,

            // Bank & totals (from selected BankProfile + AppSettings currency)
            ["BankName"] = request.BankName ?? string.Empty,
            ["AccountHolderName"] = request.AccountHolderName ?? string.Empty,
            ["AccountNo"] = request.AccountNumber ?? string.Empty,
            ["AccountNumber"] = request.AccountNumber ?? string.Empty,
            ["Branch"] = request.BranchName ?? string.Empty,
            ["BranchCode"] = request.BranchCode ?? string.Empty,
            ["BranchAddress"] = request.BranchAddress ?? string.Empty,
            ["SwiftCode"] = request.SwiftCode ?? string.Empty,
            ["IntermediaryBankName"] = request.IntermediaryBankName ?? string.Empty,
            ["IntermediaryCountry"] = request.IntermediaryCountry ?? string.Empty,
            ["IntermediaryBranch"] = request.IntermediaryBranch ?? string.Empty,
            ["IntermediarySwiftCode"] = request.IntermediarySwiftCode ?? string.Empty,
            // Default TOTAL line: TOTAL ( {{Currency}} ){{MoneyPrefix}}{{TotalAmount}}
            // MoneyPrefix is currency-aware ($ / Rs / € / …) so underline alignment stays.
            // TotalUsd / SalePrice keep "{Currency} {amount}" for older custom templates.
            ["TotalUsd"] = FormatMoney(total, currency),
            ["TotalAmount"] = FormatAmount(total),
            ["SalePrice"] = FormatMoney(price, currency),
            ["TaxAmount"] = FormatMoney(request.TaxAmount, currency),
            ["AdditionalFees"] = FormatMoney(request.AdditionalFees, currency),
            ["Currency"] = currency,
            ["MoneyPrefix"] = FormatMoneyPrefix(currency),
            ["PaymentMethod"] = request.PaymentMethod,
            ["GradeTrim"] = request.GradeTrim ?? string.Empty,
            ["Transmission"] = request.Transmission,
            ["AuctionGrade"] = request.AuctionGrade ?? string.Empty,
            ["HistoryNotes"] = request.HistoryNotes ?? string.Empty,
            ["Notes"] = request.Notes ?? string.Empty,
        };

        try
        {
            MiniWord.SaveAsByTemplate(outputPath, templatePath, values);
        }
        catch
        {
            // MiniWord creates the output file before reading the template: never leave an empty / partial
            // .docx behind when it fails (e.g. template open in Word), or the retry gets a renamed file.
            try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { /* best effort */ }
            throw;
        }

        if (openAfter)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = outputPath,
                UseShellExecute = true
            });
        }

        return Task.FromResult(outputPath);
    }

    private static string FormatInvoiceDate(DateTime date)
        => date.ToString("dd-MMM-yy", CultureInfo.InvariantCulture).ToUpperInvariant();

    /// <summary>Amount with ISO currency code (e.g. "USD 12,500") for older custom templates.</summary>
    private static string FormatMoney(decimal amount, string currency)
        => $"{currency} {amount.ToString("N0", CultureInfo.InvariantCulture)}";

    /// <summary>Amount-only figure for the default invoice layout (e.g. "6,500").</summary>
    private static string FormatAmount(decimal amount)
        => amount.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Prefix before the TOTAL amount on the MDK form (keeps underline alignment).
    /// Symbols have no trailing space; letter prefixes do (e.g. "Rs ").
    /// </summary>
    private static string FormatMoneyPrefix(string currency) => CurrencySymbols.GetMoneyPrefix(currency);

    /// <summary>
    /// Builds a minimal valid .docx (OOXML zip) with MiniWord-style {{Tag}} placeholders
    /// mirroring the MDK export invoice table structure (fallback when shipped template is missing).
    /// </summary>
    private static void CreatePlaceholderTemplate(string path)
    {
        var documentXml = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p><w:r><w:rPr><w:b/><w:sz w:val="32"/></w:rPr><w:t>INVOICE</w:t></w:r></w:p>
                <w:tbl>
                  <w:tblPr><w:tblW w:w="5000" w:type="pct"/></w:tblPr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>INVOICE</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>Invoice No:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{InvoiceNo}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t></w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>Date:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{InvoiceDate}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t></w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>Port:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Port}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t></w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>Country:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Country}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>Customer Name:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{CustomerName}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>Customer Address:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{CustomerAddress}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>Consignee Name:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{ConsigneeName}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>Consignee Address:</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{ConsigneeAddress}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                </w:tbl>
                <w:tbl>
                  <w:tblPr><w:tblW w:w="5000" w:type="pct"/></w:tblPr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>STOCK NO</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>MAKER</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>CHASSIS</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>CC</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>COLOR</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>YEAR</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>ODOMETER</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>DOOR</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>{{StockNo}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Maker}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Chassis}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{CC}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Color}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Year}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Odometer}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Door}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>CONDITION</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>STEERING</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>ENGINE No.</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>SEAT</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>BODY</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>FUEL</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>UNLADEN WEIGHT</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>C &amp; F</w:t></w:r></w:p></w:tc>
                  </w:tr>
                  <w:tr>
                    <w:tc><w:p><w:r><w:t>{{Condition}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Steering}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{EngineNo}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Seat}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Body}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{Fuel}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{UnladenWeight}}</w:t></w:r></w:p></w:tc>
                    <w:tc><w:p><w:r><w:t>{{CandF}}</w:t></w:r></w:p></w:tc>
                  </w:tr>
                </w:tbl>
                <w:p><w:r><w:rPr><w:b/><w:sz w:val="28"/></w:rPr><w:t>TOTAL ( {{Currency}} ){{MoneyPrefix}}{{TotalAmount}}</w:t></w:r></w:p>
                <w:sectPr/>
              </w:body>
            </w:document>
            """;

        var contentTypes = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            </Types>
            """;

        var rels = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """;

        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteEntry(zip, "[Content_Types].xml", contentTypes);
        WriteEntry(zip, "_rels/.rels", rels);
        WriteEntry(zip, "word/document.xml", documentXml);
    }

    private static void WriteEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }
}
