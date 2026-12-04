using CarInvoice.Core.DTOs;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>What happens when Word (or anything else) has the template or an earlier output open.</summary>
public class FileLockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CarInvoiceLockTests", Guid.NewGuid().ToString("N"));

    public FileLockTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task EarlierOutput_OpenInWord_DoesNotBlockTheNextGeneration()
    {
        var template = ShippedTemplate();
        var gen = new WordInvoiceGeneratorService();
        var first = await gen.GenerateAsync(Request(), template, _dir);

        // Word keeps the file open and locked while the user reviews it.
        using var held = new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.Read);
        var second = await gen.GenerateAsync(Request(), template, _dir);

        Assert.NotEqual(first, second);
        Assert.True(File.Exists(second));
    }

    [Fact]
    public async Task Template_OpenInWordForEditing_StillGenerates()
    {
        var template = Path.Combine(_dir, "MyTemplate.docx");
        File.Copy(ShippedTemplate(), template);

        // Word opens .docx with FileShare.Read (others may read, nobody may write).
        using var held = new FileStream(template, FileMode.Open, FileAccess.Read, FileShare.Read);
        var path = await new WordInvoiceGeneratorService().GenerateAsync(Request(), template, Path.Combine(_dir, "out"));

        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Template_LockedExclusively_FailsWithAnErrorTheUserCanActOn()
    {
        var template = Path.Combine(_dir, "Locked.docx");
        File.Copy(ShippedTemplate(), template);

        using var held = new FileStream(template, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var ex = await Assert.ThrowsAnyAsync<IOException>(
            () => new WordInvoiceGeneratorService().GenerateAsync(Request(), template, Path.Combine(_dir, "out")));

        Assert.True(ErrorText.IsSharingViolation(ex));
        Assert.Contains("Close that file", ErrorText.Describe(ex));
    }

    private static string ShippedTemplate()
    {
        var template = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "CarInvoice.Desktop", "Templates", "DefaultInvoiceTemplate.docx"));
        Assert.True(File.Exists(template), $"Missing shipped template: {template}");
        return template;
    }

    private static InvoiceGenerationRequest Request() => new()
    {
        InvoiceNumber = "234223",
        InvoiceDate = new DateTime(2025, 4, 9),
        CustomerName = "LOCK TEST LTD",
        Make = "NISSAN",
        Model = "CARAVAN",
        Year = 2019,
        ChassisCode = "VR2E26",
        ChassisNumber = "123481",
        PriceAmount = 8100,
        TotalAmount = 8100,
        Currency = "USD",
    };
}