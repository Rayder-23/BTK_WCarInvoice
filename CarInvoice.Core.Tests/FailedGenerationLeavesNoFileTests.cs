using CarInvoice.Core.DTOs;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>Found by the UI check: a failed Generate (template open in Word) used to leave a 0-byte .docx behind.</summary>
public class FailedGenerationLeavesNoFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "carinvoice-genfail-" + Guid.NewGuid().ToString("N"));

    public FailedGenerationLeavesNoFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task Invoice_TemplateLocked_ThrowsAndLeavesNoOutputFile()
    {
        var gen = new WordInvoiceGeneratorService();
        var template = gen.EnsureDefaultTemplate(Path.Combine(_dir, "Templates"));
        var output = Path.Combine(_dir, "out");
        Directory.CreateDirectory(output);
        var request = new InvoiceGenerationRequest { InvoiceNumber = "INV-TEST-0001", CustomerName = "Test", ChassisCode = "ZRR80", ChassisNumber = "0012345" };

        using (new FileStream(template, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) // "open in Word"
            await Assert.ThrowsAnyAsync<IOException>(() => gen.GenerateAsync(request, template, output));

        Assert.Empty(Directory.GetFiles(output));

        // the retry gets the normal file name, not a timestamped one
        var path = await gen.GenerateAsync(request, template, output);
        Assert.Single(Directory.GetFiles(output));
        Assert.DoesNotMatch(@"_\d{8}_\d{6}\.docx$", path);
    }
}