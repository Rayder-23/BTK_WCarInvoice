using System.Reflection;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>
/// Strict end-to-end golden tests: every scanned ECJ fixture goes through the real offline pipeline
/// (PDFium render → QR → single-pass RapidOCR → validation → translation) and every English field
/// must match exactly. No Japanese may survive into any field that reaches the review UI / .docx.
/// </summary>
public class EcjGoldenPdfTests
{
    private static string Fixture(string name)
        => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static string ModelsPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "OcrModels"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice", "OcrModels"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CarInvoice.Desktop", "OcrModels")),
        };
        return candidates.First(c => File.Exists(Path.Combine(c, "japan_PP-OCRv4_rec_mobile.onnx")));
    }

    /// <summary>Expected English values, verified by eye against the scans (and the English GP7-091089 sample).</summary>
    private static readonly Dictionary<string, Dictionary<string, string>> Golden = new()
    {
        ["GP7-091089.pdf"] = new Dictionary<string, string>
        {
            ["CertificateNo"] = "01341",
            ["ArrangementNo"] = "3741803301198826",
            ["RegistrationNo"] = "Kurashiki 330 Sa 9882",
            ["DateOfRegistration"] = "07/08/2026",
            ["FirstRegDate"] = "03/2015",
            ["ChassisNo"] = "GP7-091089",
            ["MakerTrademark"] = "Subaru",
            ["Model"] = "[133] DBA-GP7",
            ["EngineModel"] = "FB20",
            ["NameOfOwner"] = "Sanyo Kogyo Co., Ltd.",
            ["AddressOfOwner"] = "1570-10 Nakashima, Kurashiki-shi, Okayama [33501 0474]",
            ["NameOfUser"] = "***",
            ["AddressOfUser"] = "***",
            ["LocalityOfPrincipalAbode"] = "***",
            ["ClassificationOfVehicle"] = "Regular",
            ["FixedNumber"] = "5 persons",
            ["Weight"] = "1,350 kg",
            ["GrossWeight"] = "1,625 kg",
            ["EngineCapacity"] = "1.99 L",
            ["SpecificationNo"] = "16967",
            ["ClassificationNo"] = "1167",
            ["Length"] = "442 cm",
            ["Width"] = "174 cm",
            ["Height"] = "146 cm",
            ["FfWeight"] = "820 kg",
            ["RrWeight"] = "530 kg",
            ["ExportScheduledDay"] = "10/03/2027",
            ["IssueDate"] = "11/09/2026",
            ["Use"] = "Passenger",
            ["Purpose"] = "Private",
            ["TypeOfBody"] = "Station Wagon [003]",
            ["ClassificationOfFuel"] = "Petrol",
            ["MaximCarry"] = "- kg",
            ["FrWeight"] = "- kg",
            ["RfWeight"] = "- kg",
        },
        ["Ship-ECJ-GP5-3211796.pdf"] = new Dictionary<string, string>
        {
            ["CertificateNo"] = "01151",
            ["ArrangementNo"] = "3522025023090921",
            ["RegistrationNo"] = "Hamamatsu 502 Mi 9092",
            ["DateOfRegistration"] = "18/08/2026",
            ["FirstRegDate"] = "03/2015",
            ["ChassisNo"] = "GP5-3211796",
            ["MakerTrademark"] = "Honda",
            ["Model"] = "[296] DAA-GP5",
            ["EngineModel"] = "LEB-H1",
            ["NameOfOwner"] = "Takayanagi Norika",
            ["AddressOfOwner"] = "3263 Washizu, Kosai-shi, Shizuoka [22520 0183]",
            ["NameOfUser"] = "***",
            ["AddressOfUser"] = "***",
            ["LocalityOfPrincipalAbode"] = "***",
            ["ClassificationOfVehicle"] = "Small",
            ["FixedNumber"] = "5 persons",
            ["Weight"] = "1,140 kg",
            ["GrossWeight"] = "1,415 kg",
            ["EngineCapacity"] = "1.49 L",
            ["SpecificationNo"] = "17574",
            ["ClassificationNo"] = "0002",
            ["Length"] = "395 cm",
            ["Width"] = "169 cm",
            ["Height"] = "152 cm",
            ["FfWeight"] = "720 kg",
            ["RrWeight"] = "420 kg",
            ["ExportScheduledDay"] = "08/03/2027",
            ["IssueDate"] = "09/09/2026",
            ["Use"] = "Passenger",
            ["Purpose"] = "Private",
            ["TypeOfBody"] = "Station Wagon [003]",
            ["ClassificationOfFuel"] = "Petrol",
            ["MaximCarry"] = "- kg",
            ["FrWeight"] = "- kg",
            ["RfWeight"] = "- kg",
        },
        ["Ship-ECJ-GP7-1019375.pdf"] = new Dictionary<string, string>
        {
            ["CertificateNo"] = "01335",
            ["ArrangementNo"] = "3541025432801684",
            ["RegistrationNo"] = "Mie 543 Ho 168",
            ["DateOfRegistration"] = "20/08/2026",
            ["FirstRegDate"] = "09/2015",
            ["ChassisNo"] = "GP7-1019375",
            ["MakerTrademark"] = "Honda",
            ["Model"] = "[296] DAA-GP7",
            ["EngineModel"] = "LEB-H1",
            ["NameOfOwner"] = "Honda Cars Mie Co., Ltd.",
            ["AddressOfOwner"] = "381-1 Otsuka-cho, Matsusaka-shi, Mie [17079]",
            ["NameOfUser"] = "***",
            ["AddressOfUser"] = "***",
            ["LocalityOfPrincipalAbode"] = "***",
            ["ClassificationOfVehicle"] = "Small",
            ["FixedNumber"] = "5 persons",
            ["Weight"] = "1,240 kg",
            ["GrossWeight"] = "1,515 kg",
            ["EngineCapacity"] = "1.49 L",
            ["SpecificationNo"] = "18074",
            ["ClassificationNo"] = "0007",
            ["Length"] = "440 cm",
            ["Width"] = "169 cm",
            ["Height"] = "154 cm",
            ["FfWeight"] = "730 kg",
            ["RrWeight"] = "510 kg",
            ["ExportScheduledDay"] = "10/03/2027",
            ["IssueDate"] = "11/09/2026",
            ["Use"] = "Passenger",
            ["Purpose"] = "Private",
            ["TypeOfBody"] = "Station Wagon [003]",
            ["ClassificationOfFuel"] = "Petrol",
            ["MaximCarry"] = "- kg",
            ["FrWeight"] = "- kg",
            ["RfWeight"] = "- kg",
        },
        ["Ship-ECJ-ZRR80W-0092602.pdf"] = new Dictionary<string, string>
        {
            ["CertificateNo"] = "01343",
            ["ArrangementNo"] = "36130339A3596384",
            ["RegistrationNo"] = "Naniwa 39A Yu 9638",
            ["DateOfRegistration"] = "14/04/2026",
            ["FirstRegDate"] = "01/2015",
            ["ChassisNo"] = "ZRR80-0092602",
            ["MakerTrademark"] = "TOYOTA",
            ["Model"] = "[194] DBA-ZRR80W",
            ["EngineModel"] = "3ZR",
            ["NameOfOwner"] = "Hanamaru Co., Ltd.",
            ["AddressOfOwner"] = "1-14-16 Nankokita, Suminoe-ku, Osaka-shi, Osaka [13668]",
            ["NameOfUser"] = "***",
            ["AddressOfUser"] = "***",
            ["LocalityOfPrincipalAbode"] = "***",
            ["ClassificationOfVehicle"] = "Regular",
            ["FixedNumber"] = "7 persons",
            ["Weight"] = "1,600 kg",
            ["GrossWeight"] = "1,985 kg",
            ["EngineCapacity"] = "1.98 L",
            ["SpecificationNo"] = "17700",
            ["ClassificationNo"] = "0033",
            ["Length"] = "471 cm",
            ["Width"] = "173 cm",
            ["Height"] = "182 cm",
            ["FfWeight"] = "920 kg",
            ["RrWeight"] = "680 kg",
            ["ExportScheduledDay"] = "10/03/2027",
            ["IssueDate"] = "11/09/2026",
            ["Use"] = "Passenger",
            ["Purpose"] = "Private",
            ["TypeOfBody"] = "Station Wagon [003]",
            ["ClassificationOfFuel"] = "Petrol",
            ["MaximCarry"] = "- kg",
            ["FrWeight"] = "- kg",
            ["RfWeight"] = "- kg",
        },
        ["Ship-ECJ-ZRR80W-0132672.pdf"] = new Dictionary<string, string>
        {
            ["CertificateNo"] = "01345",
            ["ArrangementNo"] = "3831023003182675",
            ["RegistrationNo"] = "Ehime 300 Mu 8267",
            ["DateOfRegistration"] = "06/07/2026",
            ["FirstRegDate"] = "06/2015",
            ["ChassisNo"] = "ZRR80-0132672",
            ["MakerTrademark"] = "TOYOTA",
            ["Model"] = "[194] DBA-ZRR80W",
            ["EngineModel"] = "3ZR",
            ["NameOfOwner"] = "Toyota Corolla Ehime Co., Ltd.",
            ["AddressOfOwner"] = "1-16-5 Chuo, Matsuyama-shi, Ehime [06051]",
            ["NameOfUser"] = "Nakamoto Kota",
            ["AddressOfUser"] = "1647 Shizukawa, Toon-shi, Ehime [38514 0140]",
            ["LocalityOfPrincipalAbode"] = "***",
            ["ClassificationOfVehicle"] = "Regular",
            ["FixedNumber"] = "8 persons",
            ["Weight"] = "1,600 kg",
            ["GrossWeight"] = "2,040 kg",
            ["EngineCapacity"] = "1.98 L",
            ["SpecificationNo"] = "17700",
            ["ClassificationNo"] = "0017",
            ["Length"] = "471 cm",
            ["Width"] = "173 cm",
            ["Height"] = "182 cm",
            ["FfWeight"] = "920 kg",
            ["RrWeight"] = "680 kg",
            ["ExportScheduledDay"] = "10/03/2027",
            ["IssueDate"] = "11/09/2026",
            ["Use"] = "Passenger",
            ["Purpose"] = "Private",
            ["TypeOfBody"] = "Station Wagon [003]",
            ["ClassificationOfFuel"] = "Petrol",
            ["MaximCarry"] = "- kg",
            ["FrWeight"] = "- kg",
            ["RfWeight"] = "- kg",
        },
    };

    /// <summary>Personal names are romanized heuristically and must always be flagged for review.</summary>
    private static readonly Dictionary<string, string[]> PersonalNameFields = new()
    {
        ["Ship-ECJ-GP5-3211796.pdf"] = new[] { "NameOfOwner" },
        ["Ship-ECJ-ZRR80W-0132672.pdf"] = new[] { "NameOfUser" },
    };

    public static IEnumerable<object[]> Fixtures() => Golden.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void RenderAndQr_MatchesGoldenIdentity(string fixtureName)
    {
        var pdf = Fixture(fixtureName);
        Assert.True(File.Exists(pdf), pdf);
        var pages = EcjPdfImageExtractor.RenderPagesAtDpi(pdf, 300);
        Assert.NotEmpty(pages);
        Assert.True(pages[0].Width > 1000);
        Assert.True(pages[0].Height > 700);

        var qr = EcjQrIdentityReader.TryDecode(pages[0].PngBytes);
        Assert.True(qr.Success, $"QR failed on {fixtureName}: {qr.Error}");
        Assert.Equal(Golden[fixtureName]["ArrangementNo"], qr.ArrangementNo);
        Assert.Equal(Golden[fixtureName]["ChassisNo"], qr.ChassisNo);
    }

    [Theory(Timeout = 240_000)]
    [MemberData(nameof(Fixtures))]
    public async Task ProcessPdf_AllFieldsMatchGolden_AndNoJapaneseRemains(string fixtureName)
    {
        var pdf = Fixture(fixtureName);
        Assert.True(File.Exists(pdf), pdf);

        using var ocr = new EcjZoneOcrService(ModelsPath());
        Assert.True(ocr.IsJapaneseAvailable, ocr.UnavailableMessage);
        var svc = new EcjCertificateService(ocr, new EcjCertificateTranslator(new PassthroughGlossary(), new NullEcjFreeTextTranslator()));

        var cert = await svc.ProcessPdfAsync(pdf);

        Assert.True(cert.QrDecoded);
        Assert.NotNull(cert.PreviewImagePng);
        Assert.False(string.IsNullOrWhiteSpace(cert.RawSourceText));
        Assert.Equal(EcjCodeTables.DefaultTransportBranchDirector, cert.TransportBranchDirector);
        Assert.Equal(EcjCodeTables.DefaultAuthorityLine, cert.AuthorityLine);
        Assert.StartsWith("[TOYAMA]", cert.Note, StringComparison.Ordinal);

        var mismatches = new List<string>();
        foreach (var (field, expected) in Golden[fixtureName])
        {
            var actual = (string?)typeof(EcjCertificate).GetProperty(field)!.GetValue(cert) ?? string.Empty;
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                mismatches.Add($"{field}: expected '{expected}' but was '{actual}'");
        }
        Assert.True(mismatches.Count == 0, $"{fixtureName}:\n" + string.Join("\n", mismatches));

        Assert.Empty(FieldsWithJapanese(cert));

        foreach (var f in PersonalNameFields.GetValueOrDefault(fixtureName) ?? Array.Empty<string>())
            Assert.Contains(f, cert.NeedsReviewFields);
    }

    /// <summary>All user-visible string fields (everything except the raw OCR dump and QR payload).</summary>
    internal static List<string> FieldsWithJapanese(EcjCertificate cert)
        => typeof(EcjCertificate).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string)
                        && p.Name is not (nameof(EcjCertificate.RawSourceText) or nameof(EcjCertificate.QrPayload)))
            .Where(p => EcjFieldValidator.ContainsCjk((string?)p.GetValue(cert) ?? string.Empty))
            .Select(p => $"{p.Name}='{p.GetValue(cert)}'")
            .ToList();

    [Fact]
    public async Task Generate_Docx_ContainsTableAndChassis()
    {
        var gen = new EcjCertificateGeneratorService();
        var dir = Path.Combine(Path.GetTempPath(), "CarInvoiceEcjGolden", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var template = gen.EnsureDefaultTemplate(dir);
            var cert = new EcjCertificate
            {
                ChassisNo = "ZRR80-0132672",
                ArrangementNo = "3831023003182675",
                CertificateNo = "01345",
                MakerTrademark = "Toyota",
                TransportBranchDirector = EcjCodeTables.DefaultTransportBranchDirector,
                AuthorityLine = EcjCodeTables.DefaultAuthorityLine,
                Note = EcjCodeTables.DefaultNote,
            };
            var outPath = await gen.GenerateAsync(cert, template, dir);
            using var zip = System.IO.Compression.ZipFile.OpenRead(outPath);
            using var stream = zip.GetEntry("word/document.xml")!.Open();
            using var reader = new StreamReader(stream);
            var xml = await reader.ReadToEndAsync();
            Assert.Contains("<w:tbl", xml, StringComparison.Ordinal);
            Assert.Contains("ZRR80-0132672", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("{{TransportBranchDirector}}", xml, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    internal sealed class PassthroughGlossary : IJapaneseTranslationService
    {
        public Task ReloadAsync(CancellationToken ct = default) => Task.CompletedTask;

        public Task<string> TranslateAsync(string text, bool keepOriginalInParentheses = true, CancellationToken ct = default)
            => Task.FromResult(text);

        public Task AddOrUpdateTermAsync(string japanese, string english, string category, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
