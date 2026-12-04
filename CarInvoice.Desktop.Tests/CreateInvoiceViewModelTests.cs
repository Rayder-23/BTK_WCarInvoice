using CarInvoice.Desktop.ViewModels;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Desktop.Tests;

public class CreateInvoiceViewModelTests
{
    public CreateInvoiceViewModelTests()
    {
        // Typing must not start background lookups in these tests unless a test asks for it.
        CreateInvoiceViewModel.ChassisLookupDelay = TimeSpan.FromHours(1);
    }

    private static async Task<CreateInvoiceViewModel> FilledFormAsync(TestEnvironment env)
    {
        var vm = env.CreateInvoice();
        await vm.RefreshFromDataStoresAsync();
        vm.ChassisCode = "ZVW30";
        vm.ChassisNumber = "5123456";
        vm.Make = "TOYOTA";
        vm.Model = "PRIUS";
        vm.CustomerName = "Test Buyer Ltd";
        vm.ExteriorColor = "PEARL WHITE";
        vm.ManufacturingYear = 2015;
        vm.Mileage = 45000;
        vm.PriceAmount = 6500;
        return vm;
    }

    private static async Task<(int invoices, int customers, int vehicles)> CountsAsync(TestEnvironment env) => (
        await env.Db.Invoices.AsNoTracking().CountAsync(),
        await env.Db.Customers.AsNoTracking().CountAsync(),
        await env.Db.Vehicles.AsNoTracking().CountAsync());

    [Fact]
    public async Task Generate_Success_SavesCustomerVehicleInvoiceOnce_WithDocumentPath()
    {
        await using var env = new TestEnvironment();
        env.Word.OutputDir = env.Dir;
        var before = await CountsAsync(env);
        var vm = await FilledFormAsync(env);

        await vm.GenerateWordDocCommand.ExecuteAsync(null);

        var after = await CountsAsync(env);
        Assert.Equal((before.invoices + 1, before.customers + 1, before.vehicles + 1), after);
        var invoice = await env.Db.Invoices.AsNoTracking().OrderByDescending(i => i.Id).FirstAsync();
        Assert.Equal(vm.InvoiceNumber, invoice.InvoiceNumber);
        Assert.False(invoice.IsDraft);
        Assert.NotNull(invoice.GeneratedDocPath);
        Assert.True(File.Exists(invoice.GeneratedDocPath));
        Assert.Equal(invoice.GeneratedDocPath, vm.LastGeneratedPath);
        Assert.All(env.Word.OpenAfterFlags, f => Assert.False(f)); // never opened before the save succeeded
    }

    [Fact]
    public async Task Generate_WordFails_LeavesNoRows_AndDoesNotUseUpTheInvoiceNumber()
    {
        await using var env = new TestEnvironment();
        env.Word.OutputDir = env.Dir;
        var before = await CountsAsync(env);
        var vm = await FilledFormAsync(env);

        env.Word.Behaviour = (_, _) => throw new IOException("Template is open in Word");
        await vm.GenerateWordDocCommand.ExecuteAsync(null);

        Assert.Equal(before, await CountsAsync(env));
        Assert.Empty(env.Db.ChangeTracker.Entries());
        Assert.Contains("failed", vm.StatusMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var failedNumber = Assert.Single(env.Word.RequestedNumbers);

        env.Word.Behaviour = null;
        await vm.GenerateWordDocCommand.ExecuteAsync(null);

        Assert.Equal(before.invoices + 1, (await CountsAsync(env)).invoices);
        Assert.Equal(failedNumber, env.Word.RequestedNumbers[1]); // same number: the failure did not burn it
    }

    [Fact]
    public async Task Generate_SaveFailsAfterDocumentWritten_DeletesDocument_AndLeavesNoRows()
    {
        await using var env = new TestEnvironment();
        env.Word.OutputDir = env.Dir;
        var before = await CountsAsync(env);
        var vm = await FilledFormAsync(env);
        string? written = null;
        env.Word.Behaviour = async (req, dir) =>
        {
            written = Path.Combine(dir, req.InvoiceNumber + ".docx");
            await File.WriteAllTextAsync(written, "doc");
            // Make the commit fail after the document exists (e.g. disk full / locked database).
            await env.Db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER fail_invoice BEFORE INSERT ON Invoices BEGIN SELECT RAISE(ABORT, 'simulated save failure'); END;");
            return written;
        };

        await vm.GenerateWordDocCommand.ExecuteAsync(null);

        Assert.NotNull(written);
        Assert.False(File.Exists(written));
        Assert.Equal(before, await CountsAsync(env));
        Assert.Null(vm.LastGeneratedPath);
    }

    [Fact]
    public async Task SaveDraft_SavesAllThreeRowsTogether()
    {
        await using var env = new TestEnvironment();
        var before = await CountsAsync(env);
        var vm = await FilledFormAsync(env);

        await vm.SaveDraftCommand.ExecuteAsync(null);

        Assert.Equal((before.invoices + 1, before.customers + 1, before.vehicles + 1), await CountsAsync(env));
        Assert.True((await env.Db.Invoices.AsNoTracking().OrderByDescending(i => i.Id).FirstAsync()).IsDraft);
    }

    [Fact]
    public async Task Generate_SecondInvoiceForSameCustomerAndVehicle_ReusesRows()
    {
        await using var env = new TestEnvironment();
        env.Word.OutputDir = env.Dir;
        var before = await CountsAsync(env);
        var vm = await FilledFormAsync(env);

        await vm.GenerateWordDocCommand.ExecuteAsync(null);
        vm.PriceAmount = 7000;
        await vm.GenerateWordDocCommand.ExecuteAsync(null);

        Assert.Equal((before.invoices + 2, before.customers + 1, before.vehicles + 1), await CountsAsync(env));
        Assert.Equal(2, env.Word.RequestedNumbers.Distinct().Count());
    }

    [Theory]
    [InlineData("ZVW 30", "5123456", 6500)]   // code with a space
    [InlineData("ZVW30", "51", 6500)]         // number too short
    [InlineData("ZVW30", "5123456", 250000000)] // extra digits in the price
    public async Task Generate_BadFieldFormat_IsBlocked_BeforeAnythingIsWritten(string code, string number, decimal price)
    {
        await using var env = new TestEnvironment();
        var before = await CountsAsync(env);
        var vm = await FilledFormAsync(env);
        vm.ChassisCode = code;
        vm.ChassisNumber = number;
        vm.PriceAmount = price;

        await vm.GenerateWordDocCommand.ExecuteAsync(null);

        Assert.Empty(env.Word.RequestedNumbers);
        Assert.Equal(before, await CountsAsync(env));
        Assert.True(vm.ChassisCodeWarning || vm.ChassisNumberWarning || vm.PriceFieldWarning);
        Assert.Contains("check the highlighted", vm.VerificationPrompt ?? string.Empty);
    }

    [Fact]
    public async Task ChassisTyping_IsDebounced_IntoOneLookup()
    {
        await using var env = new TestEnvironment();
        var vm = env.CreateInvoice();
        await vm.RefreshFromDataStoresAsync();
        CreateInvoiceViewModel.ChassisLookupDelay = TimeSpan.FromMilliseconds(150);
        var start = env.Parser.ParseCalls;

        vm.ChassisCode = "ZVW30";
        foreach (var prefix in new[] { "5", "51", "512", "5123", "51234", "512345", "5123456" })
        {
            vm.ChassisNumber = prefix;
            await Task.Delay(10);
        }

        await TestEnvironment.WaitUntilAsync(() => env.Parser.ParseCalls > start);
        await Task.Delay(400); // nothing else may follow
        Assert.Equal(start + 1, env.Parser.ParseCalls);
        lock (env.Parser.Inputs)
            Assert.Equal("ZVW30 5123456", env.Parser.Inputs[^1]);
    }

    [Fact]
    public async Task ColorSuggestions_are_uppercase_even_when_glossary_is_title_case()
    {
        await using var env = new TestEnvironment();
        var white = await env.Db.JapaneseTermGlossary.SingleAsync(g => g.JapaneseTerm == "ホワイト");
        white.EnglishTranslation = "White";
        await env.Db.SaveChangesAsync();

        var vm = env.CreateInvoice();
        await vm.RefreshFromDataStoresAsync();

        Assert.Contains("WHITE", vm.ColorSuggestions);
        Assert.Contains("PEARL WHITE", vm.ColorSuggestions);
        Assert.Contains("NAVY BLUE", vm.ColorSuggestions);
        Assert.Contains("CON", vm.ColorSuggestions);
        Assert.DoesNotContain("White", vm.ColorSuggestions);
        Assert.All(vm.ColorSuggestions, c => Assert.Equal(c.ToUpperInvariant(), c));
        Assert.Equal(1, vm.ColorSuggestions.Count(c => c.Equals("WHITE", StringComparison.OrdinalIgnoreCase)));
    }
}
