using CarInvoice.Core.Services;
using CarInvoice.Data;
using CarInvoice.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>Cancel during an import (Settings page Cancel button) rolls everything back.</summary>
public class ImportCancellationTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"carinvoice-cancel-{Guid.NewGuid():N}.xlsx");
    private readonly ExcelService _excel = new(null!, null!);

    public void Dispose()
    {
        try { File.Delete(_file); } catch { /* best effort */ }
    }

    [Fact]
    public async Task CancelledChassisImport_Throws_AndWritesNothing()
    {
        _excel.WriteChassisLookupSampleTemplate(_file); // a valid workbook with sample rows
        using var conn = new SqliteConnection("DataSource=:memory:");
        conn.Open();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var uow = new UnitOfWork(db);
        var before = await db.ChassisCodeLookups.CountAsync();

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(_file, uow.ChassisLookups, cts.Token), cts.Token));

        Assert.Equal(before, await db.ChassisCodeLookups.AsNoTracking().CountAsync());
        Assert.Empty(db.ChangeTracker.Entries());

        // and the same import without cancelling still works afterwards
        var result = await uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(_file, uow.ChassisLookups));
        Assert.True(result.Inserted + result.Updated > 0);
    }
}
