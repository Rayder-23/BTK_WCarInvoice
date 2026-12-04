using System.IO.Compression;
using System.Text;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class InvoiceTemplateTagTests
{
    private static readonly string[] RequiredTags =
    [
        "InvoiceNo", "InvoiceDate", "Port", "Country",
        "CustomerName", "CustomerAddress", "ConsigneeName", "ConsigneeAddress",
        "StockNo", "Maker", "Chassis", "CC", "Color", "Year", "Odometer", "Door",
        "Condition", "Steering", "EngineNo", "Seat", "Body", "Fuel", "UnladenWeight", "CandF",
        "Currency", "MoneyPrefix", "TotalAmount",
    ];

    [Fact]
    public void ShippedDesktopTemplate_ContainsAllGeneratorTags()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "CarInvoice.Desktop", "Templates", "DefaultInvoiceTemplate.docx"));
        Assert.True(File.Exists(path), $"Missing shipped template: {path}");
        AssertTags(path);
        AssertMdkLayout(path);
    }

    [Fact]
    public void EnsureDefaultTemplate_ContainsAllGeneratorTags()
    {
        var gen = new WordInvoiceGeneratorService();
        var dir = Path.Combine(Path.GetTempPath(), "CarInvoiceInvoiceTemplateTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var template = gen.EnsureDefaultTemplate(dir);
            AssertTags(template);
            AssertMdkLayout(template);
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

    private static void AssertMdkLayout(string docxPath)
    {
        using var zip = ZipFile.OpenRead(docxPath);
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var xml = reader.ReadToEnd();
        Assert.Contains("<w:tbl", xml, StringComparison.Ordinal);
        Assert.Contains("{{Currency}}", xml, StringComparison.Ordinal);
        Assert.Contains("{{MoneyPrefix}}", xml, StringComparison.Ordinal);
        Assert.Contains("{{TotalAmount}}", xml, StringComparison.Ordinal);
        Assert.Contains("w:drawing", xml, StringComparison.Ordinal);
        Assert.Contains("w:pict", xml, StringComparison.Ordinal);
        Assert.Contains("r:embed", xml, StringComparison.Ordinal);
    }
}

