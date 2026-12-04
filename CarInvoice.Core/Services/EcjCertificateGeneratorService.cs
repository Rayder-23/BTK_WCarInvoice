using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using MiniSoftware;

namespace CarInvoice.Core.Services;

/// <summary>Generates English Export Certificate .docx files via MiniWord tags.</summary>
public sealed class EcjCertificateGeneratorService : IEcjCertificateGeneratorService
{
    public const string TemplateFileName = "EcjCertificateTemplate.docx";

    /// <inheritdoc />
    public string EnsureDefaultTemplate(string templatesDirectory)
    {
        Directory.CreateDirectory(templatesDirectory);
        var path = Path.Combine(templatesDirectory, TemplateFileName);
        if (File.Exists(path) && TemplateLooksCurrent(path))
            return path;

        // Prefer the shipped ZRR80 table template over the flat XML fallback.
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
            // Require the ZRR80 table layout + a full Word namespace set.
            // ElementTree-rewritten templates dropped most xmlns:* decls and triggered repair.
            return xml.Contains("<w:tbl", StringComparison.Ordinal)
                   && xml.Contains("{{CertificateNo}}", StringComparison.Ordinal)
                   && xml.Contains("{{ChassisNo}}", StringComparison.Ordinal)
                   && xml.Contains("{{ExportScheduledDay}}", StringComparison.Ordinal)
                   && xml.Contains("{{RegistrationNo}}", StringComparison.Ordinal)
                   && xml.Contains("{{Note}}", StringComparison.Ordinal)
                   && xml.Contains("{{TransportBranchDirector}}", StringComparison.Ordinal)
                   && xml.Contains("xmlns:w14=", StringComparison.Ordinal)
                   && xml.Contains("xmlns:r=", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public Task<string> GenerateAsync(
        EcjCertificate certificate,
        string templatePath,
        string outputDirectory,
        bool openAfter = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        if (!File.Exists(templatePath))
            templatePath = EnsureDefaultTemplate(Path.GetDirectoryName(templatePath) ?? "Templates");

        Directory.CreateDirectory(outputDirectory);
        var chassis = string.IsNullOrWhiteSpace(certificate.ChassisNo) ? "ECJ" : certificate.ChassisNo.Trim();
        var fileBase = string.Join("_", $"{chassis}-ENGLISH".Split(Path.GetInvalidFileNameChars()));
        var outputPath = Path.Combine(outputDirectory, $"{fileBase}.docx");
        if (File.Exists(outputPath))
            outputPath = Path.Combine(outputDirectory, $"{fileBase}_{DateTime.Now:yyyyMMdd_HHmmss}.docx");

        var values = new Dictionary<string, object>
        {
            ["CertificateNo"] = certificate.CertificateNo ?? string.Empty,
            ["ArrangementNo"] = certificate.ArrangementNo ?? string.Empty,
            ["RegistrationNo"] = certificate.RegistrationNo ?? string.Empty,
            ["DateOfRegistration"] = certificate.DateOfRegistration ?? string.Empty,
            ["FirstRegDate"] = certificate.FirstRegDate ?? string.Empty,
            ["ChassisNo"] = certificate.ChassisNo ?? string.Empty,
            ["MakerTrademark"] = certificate.MakerTrademark ?? string.Empty,
            ["Model"] = certificate.Model ?? string.Empty,
            ["EngineModel"] = certificate.EngineModel ?? string.Empty,
            ["NameOfUser"] = certificate.NameOfUser ?? string.Empty,
            ["AddressOfUser"] = certificate.AddressOfUser ?? string.Empty,
            ["NameOfOwner"] = certificate.NameOfOwner ?? string.Empty,
            ["AddressOfOwner"] = certificate.AddressOfOwner ?? string.Empty,
            ["LocalityOfPrincipalAbode"] = certificate.LocalityOfPrincipalAbode ?? string.Empty,
            ["ClassificationOfVehicle"] = certificate.ClassificationOfVehicle ?? string.Empty,
            ["Use"] = certificate.Use ?? string.Empty,
            ["Purpose"] = certificate.Purpose ?? string.Empty,
            ["TypeOfBody"] = certificate.TypeOfBody ?? string.Empty,
            ["FixedNumber"] = certificate.FixedNumber ?? string.Empty,
            ["MaximCarry"] = certificate.MaximCarry ?? string.Empty,
            ["Weight"] = certificate.Weight ?? string.Empty,
            ["GrossWeight"] = certificate.GrossWeight ?? string.Empty,
            ["EngineCapacity"] = certificate.EngineCapacity ?? string.Empty,
            ["ClassificationOfFuel"] = certificate.ClassificationOfFuel ?? string.Empty,
            ["SpecificationNo"] = certificate.SpecificationNo ?? string.Empty,
            ["ClassificationNo"] = certificate.ClassificationNo ?? string.Empty,
            ["Length"] = certificate.Length ?? string.Empty,
            ["Width"] = certificate.Width ?? string.Empty,
            ["Height"] = certificate.Height ?? string.Empty,
            ["FfWeight"] = certificate.FfWeight ?? string.Empty,
            ["FrWeight"] = certificate.FrWeight ?? string.Empty,
            ["RfWeight"] = certificate.RfWeight ?? string.Empty,
            ["RrWeight"] = certificate.RrWeight ?? string.Empty,
            ["ExportScheduledDay"] = certificate.ExportScheduledDay ?? string.Empty,
            ["Note"] = certificate.Note ?? string.Empty,
            ["IssueDate"] = certificate.IssueDate ?? string.Empty,
            ["AuthorityLine"] = certificate.AuthorityLine ?? string.Empty,
            ["TransportBranchDirector"] = string.IsNullOrWhiteSpace(certificate.TransportBranchDirector)
                ? (certificate.AuthorityLine ?? string.Empty)
                : certificate.TransportBranchDirector,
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

    private static void CreatePlaceholderTemplate(string path)
    {
        // Minimal table fallback when the shipped ZRR80 template is unavailable.
        static string Cell(string text) =>
            "<w:tc><w:tcPr><w:tcW w:w=\"2000\" w:type=\"dxa\"/></w:tcPr><w:p><w:r><w:t>"
            + text + "</w:t></w:r></w:p></w:tc>";
        static string Row(params string[] cells) =>
            "<w:tr>" + string.Concat(cells.Select(Cell)) + "</w:tr>";

        var table =
            Row("Registration No.", "Date of Registration", "First Reg. Date", "Chassis No.")
            + Row("{{RegistrationNo}}", "{{DateOfRegistration}}", "{{FirstRegDate}}", "{{ChassisNo}}")
            + Row("Trademark of the maker of the vehicle", "Model", "Engine Model")
            + Row("{{MakerTrademark}}", "{{Model}}", "{{EngineModel}}")
            + Row("Name of User", "{{NameOfUser}}")
            + Row("Address of User", "{{AddressOfUser}}")
            + Row("Name of Owner", "{{NameOfOwner}}")
            + Row("Address of Owner", "{{AddressOfOwner}}")
            + Row("Locality of principal abode of use", "{{LocalityOfPrincipalAbode}}")
            + Row("Classification of Vehicle", "Use", "Purpose", "Type of Body", "Fixed Number", "Maxim. Carry", "Weight", "G/Weight")
            + Row("{{ClassificationOfVehicle}}", "{{Use}}", "{{Purpose}}", "{{TypeOfBody}}", "{{FixedNumber}}", "{{MaximCarry}}", "{{Weight}}", "{{GrossWeight}}")
            + Row("Engine Capacity", "Classification of Fuel", "Specification No.", "Classification No.", "Length", "Width", "Height", "FF Weight", "FR Weight", "RF Weight", "RR Weight")
            + Row("{{EngineCapacity}}", "{{ClassificationOfFuel}}", "{{SpecificationNo}}", "{{ClassificationNo}}", "{{Length}}", "{{Width}}", "{{Height}}", "{{FfWeight}}", "{{FrWeight}}", "{{RfWeight}}", "{{RrWeight}}")
            + Row("Export scheduled day", "", "{{ExportScheduledDay}}")
            + Row("NOTE {{Note}}");

        var documentXml =
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p><w:r><w:rPr><w:b/><w:sz w:val="32"/></w:rPr><w:t>Export Certificate</w:t></w:r></w:p>
                <w:p><w:r><w:t>Certificate No {{CertificateNo}}</w:t></w:r></w:p>
                <w:p><w:r><w:t>Arrangement No {{ArrangementNo}}</w:t></w:r></w:p>
                <w:tbl>
                  <w:tblPr><w:tblW w:w="0" w:type="auto"/><w:tblBorders>
                    <w:top w:val="single" w:sz="4"/><w:left w:val="single" w:sz="4"/>
                    <w:bottom w:val="single" w:sz="4"/><w:right w:val="single" w:sz="4"/>
                    <w:insideH w:val="single" w:sz="4"/><w:insideV w:val="single" w:sz="4"/>
                  </w:tblBorders></w:tblPr>
            """
            + table
            + """
                </w:tbl>
                <w:p><w:r><w:t>DATE: {{IssueDate}}</w:t></w:r></w:p>
                <w:p><w:r><w:t>{{TransportBranchDirector}}</w:t></w:r></w:p>
                <w:p><w:r><w:t>{{AuthorityLine}}</w:t></w:r></w:p>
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
