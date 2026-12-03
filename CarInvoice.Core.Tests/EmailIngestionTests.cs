using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using Xunit;

namespace CarInvoice.Core.Tests;

public class EmailIngestionTests
{
    private sealed class StubTranslator : IJapaneseTranslationService
    {
        public Task ReloadAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> TranslateAsync(string text, bool keepOriginalInParentheses = true, CancellationToken ct = default) => Task.FromResult(text);
        public Task AddOrUpdateTermAsync(string japanese, string english, string category, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubChassisParser : IChassisParserService
    {
        public Task<ChassisParseResult> ParseAsync(string rawInput, CancellationToken ct = default)
            => Task.FromResult(new ChassisParseResult());
        public Task<ChassisLookupResult> ResolveLookupsAsync(string chassisCode, string? chassisNumber = null, CancellationToken ct = default)
            => Task.FromResult(new ChassisLookupResult());
        public string Normalize(string chassisCode, string chassisNumber) => chassisCode + "-" + chassisNumber;
    }

    private static EmailIngestionService Create() => new(new StubTranslator(), new StubChassisParser());

    [Fact]
    public async Task ParsePlainText_ReadsSubjectAndFields()
    {
        var text = "Subject: Stock offer\nStock No: A1234\nMake: Toyota\nYear: 2015\nMileage: 45,000 km\nC&F: 8,100";
        var r = await Create().ParsePlainTextAsync(text);
        Assert.Equal("Stock offer", r.Subject);
        Assert.Equal("Toyota", r.Extracted.Make);
        Assert.Equal(2015, r.Extracted.Year);
    }

    [Fact]
    public async Task ParseMessageFile_Eml_ReadsHeadersAndBody()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ingest-{Guid.NewGuid():N}.eml");
        try
        {
            await File.WriteAllTextAsync(path,
                "From: Buyer <buyer@example.com>\r\nTo: me@example.com\r\nSubject: Offer\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\n\r\nMake: Nissan\r\nYear: 2018\r\n");
            var r = await Create().ParseMessageFileAsync(path);
            Assert.Equal("Offer", r.Subject);
            Assert.Equal("buyer@example.com", r.SenderEmail);
            Assert.Equal("Nissan", r.Extracted.Make);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParseMessageFile_UnsupportedExtension_Throws()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ingest-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(path, "x");
        try { await Assert.ThrowsAsync<NotSupportedException>(() => Create().ParseMessageFileAsync(path)); }
        finally { File.Delete(path); }
    }
}
