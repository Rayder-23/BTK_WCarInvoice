using System.IO.Compression;
using System.Text;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class EcjTemplateTagTests
{
    private static readonly string[] RequiredTags =
    [
        "CertificateNo", "ArrangementNo", "RegistrationNo", "DateOfRegistration", "FirstRegDate",
        "ChassisNo", "MakerTrademark", "Model", "EngineModel",
        "NameOfUser", "AddressOfUser", "NameOfOwner", "AddressOfOwner", "LocalityOfPrincipalAbode",
        "ClassificationOfVehicle", "Use", "Purpose", "TypeOfBody", "FixedNumber", "MaximCarry",
        "Weight", "GrossWeight", "EngineCapacity", "ClassificationOfFuel",
        "SpecificationNo", "ClassificationNo", "Length", "Width", "Height",
        "FfWeight", "FrWeight", "RfWeight", "RrWeight",
        "ExportScheduledDay", "Note", "IssueDate", "AuthorityLine", "TransportBranchDirector",
    ];

    [Fact]
    public void ShippedDesktopTemplate_ContainsAllGeneratorTags()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "CarInvoice.Desktop", "Templates", "EcjCertificateTemplate.docx"));
        Assert.True(File.Exists(path), $"Missing shipped template: {path}");
        AssertTags(path);
    }

    [Fact]
    public void EnsureDefaultTemplate_ContainsAllGeneratorTags()
    {
        var gen = new EcjCertificateGeneratorService();
        var dir = Path.Combine(Path.GetTempPath(), "CarInvoiceEcjTemplateTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var template = gen.EnsureDefaultTemplate(dir);
            AssertTags(template);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    private static void AssertTags(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var xml = reader.ReadToEnd();
        foreach (var tag in RequiredTags)
            Assert.Contains("{{" + tag + "}}", xml, StringComparison.Ordinal);
    }
}
