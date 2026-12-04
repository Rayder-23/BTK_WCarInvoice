using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using CarInvoice.Data;
using CarInvoice.Data.Repositories;
using CarInvoice.Desktop.Services;
using CarInvoice.Desktop.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

// View models share static seams (confirm/inform overrides, delays, UI state file): run tests one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CarInvoice.Desktop.Tests;

/// <summary>
/// The app's real AppDbContext / UnitOfWork / services on in-memory SQLite (seeded like a fresh install),
/// a fake Word generator, and no dialogs: confirmations answer "yes", message boxes are recorded.
/// Crash log and UI state go to a temp folder, never to the user's real %LOCALAPPDATA%\CarInvoice.
/// </summary>
public sealed class TestEnvironment : IAsyncDisposable
{
    private readonly SqliteConnection _conn;
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "carinvoice-vm-test-" + Guid.NewGuid().ToString("N"));
    public AppDbContext Db { get; }
    public UnitOfWork Uow { get; }
    public FakeWordGenerator Word { get; } = new();
    public CountingChassisParser Parser { get; }
    public JapaneseTranslationService Translator { get; }
    public AppSettingsService Settings { get; }
    public List<string> Messages { get; } = new();

    public TestEnvironment()
    {
        Directory.CreateDirectory(Dir);
        CrashLog.LogPath = Path.Combine(Dir, "crash.log");
        UiStateStore.FilePath = Path.Combine(Dir, "ui-state.json");
        UiStateStore.Reset();
        ViewModelBase.ConfirmOverride = _ => true;
        ViewModelBase.InformOverride = Messages.Add;

        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
        Db.Database.EnsureCreated();
        Uow = new UnitOfWork(Db);
        Parser = new CountingChassisParser(new ChassisParserService(Uow));
        Translator = new JapaneseTranslationService(Uow);
        Settings = new AppSettingsService(Db);
    }

    public CreateInvoiceViewModel CreateInvoice()
    {
        var excel = new ExcelService(Translator, Parser);
        var vm = new CreateInvoiceViewModel(
            Uow, Parser, Translator, new EmailIngestionService(Translator, Parser), excel, Word, Settings,
            new MailDraftService(), new DictionaryLearningService(Uow, Translator));
        vm.ConfirmCriticalFields = () => true; // the modal verification dialog
        return vm;
    }

    public SettingsViewModel SettingsPage() =>
        new(Uow, Settings, Translator, Word, null!, new ExcelService(Translator, Parser));

    public async ValueTask DisposeAsync()
    {
        ViewModelBase.ConfirmOverride = null;
        ViewModelBase.InformOverride = null;
        await Db.DisposeAsync();
        await _conn.DisposeAsync();
        try { Directory.Delete(Dir, recursive: true); } catch { /* best effort */ }
    }

    /// <summary>Polls until <paramref name="condition"/> is true (async view-model work), or fails after a timeout.</summary>
    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException("Condition not met in time.");
            await Task.Delay(20);
        }
    }
}

/// <summary>Records each request; writes a small file per invoice, or runs a custom behaviour.</summary>
public sealed class FakeWordGenerator : IWordInvoiceGeneratorService
{
    public List<string> RequestedNumbers { get; } = new();
    public List<bool> OpenAfterFlags { get; } = new();
    public Func<InvoiceGenerationRequest, string, Task<string>>? Behaviour { get; set; }
    public string OutputDir { get; set; } = Path.GetTempPath();

    public string EnsureDefaultTemplate(string templatesDirectory) => Path.Combine(templatesDirectory, "fake.docx");
    public bool IsCurrentTemplate(string templatePath) => true;

    public async Task<string> GenerateAsync(InvoiceGenerationRequest request, string templatePath, string outputDirectory,
        bool openAfter = false, CancellationToken ct = default)
    {
        RequestedNumbers.Add(request.InvoiceNumber);
        OpenAfterFlags.Add(openAfter);
        if (Behaviour is not null)
            return await Behaviour(request, OutputDir);
        Directory.CreateDirectory(OutputDir);
        var path = Path.Combine(OutputDir, request.InvoiceNumber + ".docx");
        await File.WriteAllTextAsync(path, "fake invoice", ct);
        return path;
    }
}

/// <summary>Real chassis parser that counts lookups (debounce tests).</summary>
public sealed class CountingChassisParser : IChassisParserService
{
    private readonly IChassisParserService _inner;
    private int _parseCalls;
    public CountingChassisParser(IChassisParserService inner) => _inner = inner;
    public int ParseCalls => Volatile.Read(ref _parseCalls);
    public List<string> Inputs { get; } = new();

    public Task<ChassisParseResult> ParseAsync(string rawInput, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _parseCalls);
        lock (Inputs) Inputs.Add(rawInput);
        return _inner.ParseAsync(rawInput, ct);
    }

    public Task<ChassisLookupResult> ResolveLookupsAsync(string chassisCode, string? chassisNumber = null, CancellationToken ct = default)
        => _inner.ResolveLookupsAsync(chassisCode, chassisNumber, ct);

    public string Normalize(string chassisCode, string chassisNumber) => _inner.Normalize(chassisCode, chassisNumber);
}
