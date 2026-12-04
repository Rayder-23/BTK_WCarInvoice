using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class InvoiceCurrencyTests
{
    [Theory]
    [InlineData("USD", "$", "$")]
    [InlineData("usd", "$", "$")]
    [InlineData(" PKR ", "Rs", "Rs\u00A0")]
    [InlineData("EUR", "€", "€")]
    [InlineData("GBP", "£", "£")]
    [InlineData("JPY", "¥", "¥")]
    [InlineData("AED", "AED", "AED\u00A0")]
    [InlineData("XYZ", "XYZ", "XYZ\u00A0")]
    [InlineData("", "$", "$")]
    [InlineData(null, "$", "$")]
    public void Mapping_ReturnsExpectedSymbolAndPrefix(string? code, string symbol, string prefix)
    {
        Assert.Equal(symbol, CurrencySymbols.GetSymbol(code));
        Assert.Equal(prefix, CurrencySymbols.GetMoneyPrefix(code));
    }

    [Theory]
    [InlineData("PKR")]
    [InlineData("JPY")]
    [InlineData("EUR")]
    [InlineData("GBP")]
    [InlineData("AED")]
    public void NonUsdSymbol_IsNeverDollar(string code)
        => Assert.DoesNotContain('$', CurrencySymbols.GetMoneyPrefix(code));

    [Fact]
    public async Task GeneratedInvoice_Pkr_HasNoDollarSign()
    {
        var text = await GenerateAndReadText("PKR", "PKR");
        Assert.DoesNotContain("$", text);
        Assert.Contains("PKR", text);
        Assert.Contains("Rs\u00A08,100", text);
        Assert.DoesNotContain("{{", text);
    }

    [Fact]
    public async Task GeneratedInvoice_Usd_UsesDollarSign()
    {
        var text = await GenerateAndReadText("USD", "USD");
        Assert.Contains("$8,100", text);
        Assert.DoesNotContain("{{", text);
    }

    [Theory]
    [InlineData("JPY", "¥8,100")]
    [InlineData("EUR", "€8,100")]
    [InlineData("GBP", "£8,100")]
    [InlineData("AED", "AED\u00A08,100")]
    public async Task GeneratedInvoice_OtherCurrencies_UseOwnSign(string code, string expected)
    {
        var text = await GenerateAndReadText(code, code);
        Assert.DoesNotContain("$", text);
        Assert.Contains(expected, text);
    }

    private static async Task<string> GenerateAndReadText(string currency, string label)
    {
        var template = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "CarInvoice.Desktop", "Templates", "DefaultInvoiceTemplate.docx"));
        Assert.True(File.Exists(template), $"Missing shipped template: {template}");

        var outDir = Path.Combine(Path.GetTempPath(), "CarInvoiceCurrencyTests", Guid.NewGuid().ToString("N"));
        try
        {
            var path = await new WordInvoiceGeneratorService()
                .GenerateAsync(SampleRequest(currency), template, outDir);

            // Optional: keep the generated .docx for visual inspection.
            var keep = Environment.GetEnvironmentVariable("CARINVOICE_RENDER_DIR");
            if (!string.IsNullOrWhiteSpace(keep))
            {
                Directory.CreateDirectory(keep);
                File.Copy(path, Path.Combine(keep, $"invoice-{label}.docx"), overwrite: true);
            }

            using var zip = ZipFile.OpenRead(path);
            using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open(), Encoding.UTF8);
            var xml = reader.ReadToEnd();
            // Concatenate text nodes in order so split runs read as the visible text.
            return string.Concat(Regex.Matches(xml, "<w:t(?: [^>]*)?>([^<]*)</w:t>")
                .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)));
        }
        finally
        {
            try { Directory.Delete(outDir, recursive: true); } catch { /* ignore */ }
        }
    }

    /// <summary>Mirrors the customer sample ECJ/VR2E26-123481-INV.pdf (invoice 234223).</summary>
    private static InvoiceGenerationRequest SampleRequest(string currency) => new()
    {
        InvoiceNumber = "234223",
        InvoiceDate = new DateTime(2025, 4, 9),
        DestinationPort = "KINGSTON",
        DestinationCountry = "JAMAICA",
        CustomerName = "S & A STARSHINE INVESTMENT LIMITED",
        CustomerAddress = "11 Melrose Avenue, Kingston 10",
        ConsigneeName = "S & A STARSHINE INVESTMENT LIMITED",
        ConsigneeAddress = "11 Melrose Avenue, Kingston 10",
        StockNumber = "112274",
        Make = "NISSAN",
        Model = "CARAVAN",
        Year = 2019,
        ChassisCode = "VR2E26",
        ChassisNumber = "123481",
        EngineCc = 2000,
        EngineNumber = "QR20",
        Color = "CON",
        Mileage = 147000,
        MileageUnit = "KM",
        Doors = 5,
        Condition = "USED",
        Steering = "RHD",
        Seats = 6,
        BodyType = "MINI BUS",
        FuelType = "PETROL",
        UnladenWeightKg = 1750,
        PriceAmount = 8100,
        TotalAmount = 8100,
        Currency = currency,
    };
}
