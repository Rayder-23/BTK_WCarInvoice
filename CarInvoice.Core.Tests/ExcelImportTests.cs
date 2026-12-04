using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using CarInvoice.Data;
using CarInvoice.Data.Repositories;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>
/// Excel dictionary imports against the app's real AppDbContext / UnitOfWork (in-memory SQLite, seeded):
/// duplicates and invalid rows are reported (not thrown), and an import is a single all-or-nothing transaction.
/// </summary>
public class ExcelImportTests : IDisposable
{
    private static readonly string[] ChassisHeaders =
    {
        "ChassisCode", "DefaultMake", "DefaultModel", "SerialPrefixOrRange", "DefaultEngineCc",
        "DefaultFuelType", "DefaultBodyType", "DefaultDoors", "DefaultSeats", "DefaultEngineNo", "Notes"
    };

    private readonly List<string> _tempFiles = new();
    private readonly ExcelService _excel = new(null!, null!); // import paths below never touch the translator/parser

    public void Dispose()
    {
        foreach (var f in _tempFiles)
        {
            try { File.Delete(f); } catch { /* best effort */ }
        }
    }

    // ---------- chassis ----------

    [Fact]
    public async Task Chassis_Import_ReportsInFileDuplicates_InvalidRows_AndBadNumbers_WithoutFailing()
    {
        await using var t = TestDb.Create();
        var before = await t.Db.ChassisCodeLookups.CountAsync();
        var path = Xlsx(ChassisHeaders,
            Row("ZZT100", "TOYOTA", "TESTCAR", "", "1500", "PETROL", "SEDAN", "4", "5", "", "first"),   // row 2 ok
            Row("ZZT101", "TOYOTA", "TESTCAR2", "", "abc", "PETROL", "", "", "", "", ""),               // row 3 ok, cc warning
            Row("zzt100", "toyota", "testcar", "", "1800", "DIESEL", "", "", "", "", "second"),         // row 4 dup of row 2 (case-insensitive)
            Row("ZZT102", "TOYOTA", "", "", "", "", "", "", "", "", ""),                                // row 5 invalid: no model
            Row("", "", "", "", "", "", "", "", "", "", ""),                                            // row 6 blank: ignored
            Row("ZZT103", "NISSAN", "TESTCAR3", "", "2,000", "PETROL", "", "", "", "", ""));            // row 7 ok (thousands separator)

        var result = await t.Uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(path, t.Uow.ChassisLookups));

        Assert.Equal(3, result.Inserted);
        Assert.Equal(0, result.Updated);
        Assert.Equal(1, result.DuplicateRowsInFile);
        Assert.Equal(1, result.InvalidRows);
        Assert.Equal(1, result.Warnings);
        Assert.Equal(2, result.Skipped);
        Assert.Contains(result.Issues, i => i.StartsWith("Row 4:") && i.Contains("duplicate of row 2"));
        Assert.Contains(result.Issues, i => i.StartsWith("Row 5:") && i.Contains("DefaultModel"));
        Assert.Contains(result.Issues, i => i.StartsWith("Row 3:") && i.Contains("DefaultEngineCc"));
        Assert.True(result.HasIssues);
        Assert.Contains("skipped 2", result.Summary);

        Assert.Equal(before + 3, await t.Db.ChassisCodeLookups.CountAsync());
        var first = await t.Db.ChassisCodeLookups.AsNoTracking().SingleAsync(c => c.ChassisCode == "ZZT100");
        Assert.Equal("first", first.Notes);          // first row wins
        Assert.Equal(1500, first.DefaultEngineCc);
        Assert.Equal(2000, (await t.Db.ChassisCodeLookups.AsNoTracking().SingleAsync(c => c.ChassisCode == "ZZT103")).DefaultEngineCc);
        Assert.Empty(t.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Chassis_Import_RowsAlreadyInDatabase_AreUpdatedNotDuplicated_AndListed()
    {
        await using var t = TestDb.Create();
        var seeded = await t.Db.ChassisCodeLookups.AsNoTracking().OrderBy(c => c.Id).FirstAsync();
        var count = await t.Db.ChassisCodeLookups.CountAsync();

        var path = Xlsx(ChassisHeaders,
            Row(seeded.ChassisCode.ToLowerInvariant(), seeded.DefaultMake.ToUpperInvariant(), seeded.DefaultModel,
                seeded.SerialPrefixOrRange ?? "", "1234", "HYBRID", "", "", "", "", "edited by import"));

        var result = await t.Uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(path, t.Uow.ChassisLookups));

        Assert.Equal(0, result.Inserted);
        Assert.Equal(1, result.Updated);
        Assert.Single(result.UpdatedExisting);
        Assert.Contains("Already in the database", result.Details);
        Assert.Equal(count, await t.Db.ChassisCodeLookups.CountAsync());
        var row = await t.Db.ChassisCodeLookups.AsNoTracking().SingleAsync(c => c.Id == seeded.Id);
        Assert.Equal("edited by import", row.Notes);
        Assert.Equal(1234, row.DefaultEngineCc);
        Assert.Equal("HYBRID", row.DefaultFuelType);
    }

    [Fact]
    public async Task Chassis_Import_UpdatesRowTheContextAlreadyTracks()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.ChassisCodeLookups.OrderBy(c => c.Id).FirstAsync(); // e.g. left over from a Create Invoice lookup
        var path = Xlsx(ChassisHeaders,
            Row(tracked.ChassisCode, tracked.DefaultMake, tracked.DefaultModel, tracked.SerialPrefixOrRange ?? "",
                "999", "PETROL", "", "", "", "", "tracked-copy-update"));

        var result = await t.Uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(path, t.Uow.ChassisLookups));

        Assert.Equal(1, result.Updated);
        var row = await t.Db.ChassisCodeLookups.AsNoTracking().SingleAsync(c => c.Id == tracked.Id);
        Assert.Equal("tracked-copy-update", row.Notes);
        Assert.Equal(999, row.DefaultEngineCc);
    }

    [Fact]
    public async Task Chassis_Import_MissingRequiredColumns_Throws_AndChangesNothing()
    {
        await using var t = TestDb.Create();
        var count = await t.Db.ChassisCodeLookups.CountAsync();
        var path = Xlsx(new[] { "ChassisCode", "Notes" }, Row("ZZT200", "x"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => t.Uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(path, t.Uow.ChassisLookups)));

        Assert.Contains("Required columns", ex.Message);
        Assert.Equal(count, await t.Db.ChassisCodeLookups.CountAsync());
    }

    // ---------- glossary ----------

    [Fact]
    public async Task Glossary_Import_ReportsDuplicatesInvalidAndExisting()
    {
        await using var t = TestDb.Create();
        var seeded = await t.Db.JapaneseTermGlossary.AsNoTracking().OrderBy(g => g.Id).FirstAsync();
        var count = await t.Db.JapaneseTermGlossary.CountAsync();
        var path = Xlsx(new[] { "JapaneseTerm", "EnglishTranslation", "Category" },
            Row("試験一", "Test one", "Grade/Spec"),                  // row 2 new
            Row("試験一", "Test one again", "Grade/Spec"),            // row 3 duplicate of row 2
            Row("試験二", "", "Grade/Spec"),                          // row 4 invalid (no English)
            Row(seeded.JapaneseTerm, "Changed meaning", "Color"));   // row 5 already in DB

        var result = await t.Uow.AtomicAsync(() => _excel.ImportGlossaryAsync(path, t.Uow.Glossary));

        Assert.Equal(1, result.Inserted);
        Assert.Equal(1, result.Updated);
        Assert.Equal(1, result.DuplicateRowsInFile);
        Assert.Equal(1, result.InvalidRows);
        Assert.Equal(count + 1, await t.Db.JapaneseTermGlossary.CountAsync());
        Assert.Equal("Test one", (await t.Db.JapaneseTermGlossary.AsNoTracking().SingleAsync(g => g.JapaneseTerm == "試験一")).EnglishTranslation);
        var changed = await t.Db.JapaneseTermGlossary.AsNoTracking().SingleAsync(g => g.Id == seeded.Id);
        Assert.Equal("Changed meaning", changed.EnglishTranslation);
        Assert.Equal("Color", changed.Category);
    }

    // ---------- bank profiles ----------

    [Fact]
    public async Task Bank_Import_ReportsDuplicates_InvalidRows_AndExtraDefaults()
    {
        await using var t = TestDb.Create();
        var headers = new[] { "ProfileName", "IsDefault", "BankName", "AccountNumber" };
        var path = Xlsx(headers,
            Row("Test Bank A", "yes", "Bank A", "111"),   // row 2 new, default
            Row("TEST BANK A", "", "Bank A2", "222"),     // row 3 duplicate (case-insensitive)
            Row("Test Bank B", "yes", "Bank B", "333"),   // row 4 new, second default -> warning, imported non-default
            Row("Test Bank C", "", "", "444"));           // row 5 invalid: no bank name

        var result = await t.Uow.AtomicAsync(() => _excel.ImportBankProfilesAsync(path, t.Uow.BankProfiles));

        Assert.Equal(2, result.Inserted);
        Assert.Equal(1, result.DuplicateRowsInFile);
        Assert.Equal(1, result.InvalidRows);
        Assert.Equal(1, result.Warnings);
        Assert.Contains(result.Issues, i => i.StartsWith("Row 4:") && i.Contains("IsDefault"));
        var a = await t.Db.BankProfiles.AsNoTracking().SingleAsync(b => b.ProfileName == "Test Bank A");
        var b2 = await t.Db.BankProfiles.AsNoTracking().SingleAsync(b => b.ProfileName == "Test Bank B");
        Assert.True(a.IsDefault);
        Assert.Equal("111", a.AccountNumber);
        Assert.False(b2.IsDefault);
    }

    // ---------- all-or-nothing / exclusivity ----------

    [Fact]
    public async Task AtomicAsync_WhenWorkThrowsAfterImport_RollsBackEverything_AndLeavesTrackerClean()
    {
        await using var t = TestDb.Create();
        var count = await t.Db.ChassisCodeLookups.CountAsync();
        var path = Xlsx(ChassisHeaders, Row("ZZT300", "TOYOTA", "ROLLBACK", "", "", "", "", "", "", "", ""));

        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Uow.AtomicAsync<int>(async () =>
        {
            await _excel.ImportChassisLookupsAsync(path, t.Uow.ChassisLookups);
            throw new InvalidOperationException("boom after import");
        }));

        Assert.Equal(count, await t.Db.ChassisCodeLookups.CountAsync());
        Assert.Empty(t.Db.ChangeTracker.Entries());
        // and the shared context still works afterwards
        await t.Uow.ChassisLookups.AddAsync(new ChassisCodeLookup { ChassisCode = "ZZT301", DefaultMake = "A", DefaultModel = "B" });
        await t.Uow.SaveChangesAsync();
        Assert.Equal(count + 1, await t.Db.ChassisCodeLookups.CountAsync());
    }

    [Fact]
    public async Task AtomicAsync_WhenSaveFails_PersistsNothing_AndNextOperationSucceeds()
    {
        await using var t = TestDb.Create();
        var count = await t.Db.ChassisCodeLookups.CountAsync();

        // Two rows with the same unique key in one unit: the save must fail as a whole.
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => t.Uow.AtomicAsync(async () =>
        {
            await t.Uow.ChassisLookups.AddAsync(new ChassisCodeLookup { ChassisCode = "ZZT400", DefaultMake = "M", DefaultModel = "X", SerialPrefixOrRange = "S1" });
            await t.Uow.ChassisLookups.AddAsync(new ChassisCodeLookup { ChassisCode = "ZZT401", DefaultMake = "M", DefaultModel = "Y", SerialPrefixOrRange = "S1" });
            await t.Uow.ChassisLookups.AddAsync(new ChassisCodeLookup { ChassisCode = "ZZT401", DefaultMake = "M", DefaultModel = "Y", SerialPrefixOrRange = "S1" });
            return 0;
        }));

        Assert.Equal(count, await t.Db.ChassisCodeLookups.CountAsync()); // ZZT400 rolled back too
        Assert.Empty(t.Db.ChangeTracker.Entries());
        await t.Uow.AtomicAsync(async () =>
        {
            await t.Uow.ChassisLookups.AddAsync(new ChassisCodeLookup { ChassisCode = "ZZT402", DefaultMake = "M", DefaultModel = "Z" });
            return 0;
        });
        Assert.Equal(count + 1, await t.Db.ChassisCodeLookups.CountAsync());
    }

    [Fact]
    public async Task AtomicAsync_HoldsTheContextLock_WhileTheImportRuns()
    {
        await using var t = TestDb.Create();
        var started = new TaskCompletionSource();
        var gate = new TaskCompletionSource();

        var first = t.Uow.AtomicAsync(async () =>
        {
            started.SetResult();
            await gate.Task;
            return 1;
        });
        await started.Task;

        Assert.Equal(0, t.Db.Sync.CurrentCount); // locked: other exclusive work must wait

        var secondRan = false;
        var second = t.Uow.ExclusiveAsync(() => { secondRan = true; return Task.CompletedTask; });
        await Task.Delay(100);
        Assert.False(secondRan);

        gate.SetResult();
        await first;
        await second;
        Assert.True(secondRan);
        Assert.Equal(1, t.Db.Sync.CurrentCount);
    }

    // ---------- helpers ----------

    private static string?[] Row(params string?[] cells) => cells;

    private string Xlsx(string[] headers, params string?[][] rows)
    {
        var path = Path.Combine(Path.GetTempPath(), $"import-test-{Guid.NewGuid():N}.xlsx");
        _tempFiles.Add(path);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Sheet1");
        for (var c = 0; c < headers.Length; c++)
            ws.Cell(1, c + 1).Value = headers[c];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                if (!string.IsNullOrEmpty(rows[r][c]))
                    ws.Cell(r + 2, c + 1).SetValue(rows[r][c]!);
        wb.SaveAs(path);
        return path;
    }

    private sealed class TestDb : IAsyncDisposable
    {
        private readonly SqliteConnection _conn;
        public AppDbContext Db { get; }
        public UnitOfWork Uow { get; }

        private TestDb(SqliteConnection conn, AppDbContext db)
        {
            _conn = conn;
            Db = db;
            Uow = new UnitOfWork(db);
        }

        public static TestDb Create()
        {
            var conn = new SqliteConnection("DataSource=:memory:");
            conn.Open();
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
            var db = new AppDbContext(options);
            db.Database.EnsureCreated(); // schema + HasData seed rows, same model as the app
            return new TestDb(conn, db);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _conn.DisposeAsync();
        }
    }
}
