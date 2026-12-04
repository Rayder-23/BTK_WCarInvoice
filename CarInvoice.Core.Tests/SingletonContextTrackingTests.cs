using System.Collections.Concurrent;
using CarInvoice.Core.Entities;
using CarInvoice.Data;
using CarInvoice.Data.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>
/// Reproduces the Settings crash: the app's singleton DbContext already tracks a row (Create Invoice
/// lookup, glossary save, ...) while the Settings grids hold a separate AsNoTracking copy with the same key.
/// Runs against real SQLite (in-memory) with the app's AppDbContext, UnitOfWork and seed data.
/// </summary>
public class SingletonContextTrackingTests
{
    // ---------- control: what the original code did ----------

    [Fact]
    public async Task Control_RawEfRemove_OfUntrackedCopy_WhileSameKeyTracked_Throws()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.ChassisCodeLookups.OrderBy(c => c.Id).FirstAsync();
        var copy = (await t.Uow.ChassisLookups.GetAllAsync()).First(c => c.Id == tracked.Id);
        Assert.NotSame(tracked, copy);

        // This is the exception that used to escape a WPF command and kill the process.
        Assert.Throws<InvalidOperationException>(() => t.Db.ChassisCodeLookups.Remove(copy));
    }

    // ---------- chassis ----------

    [Fact]
    public async Task Chassis_Delete_AsNoTrackingCopy_WhileSameKeyTracked_Succeeds()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.ChassisCodeLookups.OrderBy(c => c.Id).FirstAsync();
        var copy = (await t.Uow.ChassisLookups.GetAllAsync()).First(c => c.Id == tracked.Id);

        t.Uow.ChassisLookups.Remove(copy);
        await t.Uow.SaveChangesAsync();

        Assert.False(await t.Db.ChassisCodeLookups.AsNoTracking().AnyAsync(c => c.Id == copy.Id));
        Assert.Empty(t.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Chassis_Update_AsNoTrackingCopy_WhileSameKeyTracked_Persists()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.ChassisCodeLookups.OrderBy(c => c.Id).FirstAsync();
        var copy = (await t.Uow.ChassisLookups.GetAllAsync()).First(c => c.Id == tracked.Id);

        copy.Notes = "edited from settings grid";
        copy.DefaultEngineCc = 1234;
        t.Uow.ChassisLookups.Update(copy);
        await t.Uow.SaveChangesAsync();

        var row = await t.Db.ChassisCodeLookups.AsNoTracking().SingleAsync(c => c.Id == copy.Id);
        Assert.Equal("edited from settings grid", row.Notes);
        Assert.Equal(1234, row.DefaultEngineCc);
        Assert.Equal(copy.ChassisCode, row.ChassisCode);
    }

    // ---------- glossary ----------

    [Fact]
    public async Task Glossary_Delete_AsNoTrackingCopy_WhileSameKeyTracked_Succeeds()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.JapaneseTermGlossary.OrderBy(g => g.Id).FirstAsync();
        var copy = (await t.Uow.Glossary.GetAllOrderedAsync()).First(g => g.Id == tracked.Id);
        Assert.NotSame(tracked, copy);

        t.Uow.Glossary.Remove(copy);
        await t.Uow.SaveChangesAsync();

        Assert.False(await t.Db.JapaneseTermGlossary.AsNoTracking().AnyAsync(g => g.Id == copy.Id));
        Assert.Empty(t.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Glossary_Update_AsNoTrackingCopy_WhileSameKeyTracked_Persists()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.JapaneseTermGlossary.OrderBy(g => g.Id).FirstAsync();
        var copy = (await t.Uow.Glossary.GetAllOrderedAsync()).First(g => g.Id == tracked.Id);

        copy.EnglishTranslation = "Edited Translation";
        t.Uow.Glossary.Update(copy);
        await t.Uow.SaveChangesAsync();

        var row = await t.Db.JapaneseTermGlossary.AsNoTracking().SingleAsync(g => g.Id == copy.Id);
        Assert.Equal("Edited Translation", row.EnglishTranslation);
        Assert.Equal(copy.JapaneseTerm, row.JapaneseTerm);
    }

    // ---------- bank profiles ----------

    [Fact]
    public async Task Bank_Delete_AsNoTrackingCopy_WhileSameKeyTracked_Succeeds()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.BankProfiles.OrderBy(b => b.Id).FirstAsync();
        var copy = (await t.Uow.BankProfiles.GetAllOrderedAsync()).First(b => b.Id == tracked.Id);
        Assert.NotSame(tracked, copy);

        t.Uow.BankProfiles.Remove(copy);
        await t.Uow.SaveChangesAsync();

        Assert.False(await t.Db.BankProfiles.AsNoTracking().AnyAsync(b => b.Id == copy.Id));
        Assert.Empty(t.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Bank_Update_AsNoTrackingCopy_WhileSameKeyTracked_Persists()
    {
        await using var t = TestDb.Create();
        var tracked = await t.Db.BankProfiles.OrderBy(b => b.Id).FirstAsync();
        var copy = (await t.Uow.BankProfiles.GetAllOrderedAsync()).First(b => b.Id == tracked.Id);

        copy.BankName = "Edited Bank Ltd";
        copy.BranchCode = "9999";
        t.Uow.BankProfiles.Update(copy);
        await t.Uow.SaveChangesAsync();

        var row = await t.Db.BankProfiles.AsNoTracking().SingleAsync(b => b.Id == copy.Id);
        Assert.Equal("Edited Bank Ltd", row.BankName);
        Assert.Equal("9999", row.BranchCode);
    }

    // ---------- lookups must not pollute the tracker ----------

    [Fact]
    public async Task Lookups_FindExact_And_FindByJapaneseTerm_DoNotTrack()
    {
        await using var t = TestDb.Create();
        var chassis = (await t.Uow.ChassisLookups.GetAllAsync()).First();
        var term = (await t.Uow.Glossary.GetAllOrderedAsync()).First();

        var found = await t.Uow.ChassisLookups.FindExactAsync(
            chassis.ChassisCode, chassis.DefaultMake, chassis.DefaultModel, chassis.SerialPrefixOrRange);
        var foundTerm = await t.Uow.Glossary.FindByJapaneseTermAsync(term.JapaneseTerm);

        Assert.NotNull(found);
        Assert.NotNull(foundTerm);
        Assert.Empty(t.Db.ChangeTracker.Entries());
    }

    // ---------- a failed save must not poison later saves ----------

    [Fact]
    public async Task FailedSave_ClearsTracker_SoLaterSavesStillWork()
    {
        await using var t = TestDb.Create();

        ChassisCodeLookup Make(string serial) => new()
        {
            ChassisCode = "DUPTEST",
            DefaultMake = "TOYOTA",
            DefaultModel = "TESTCAR",
            SerialPrefixOrRange = serial,
            DefaultFuelType = "PETROL"
        };

        await t.Uow.ChassisLookups.AddAsync(Make("1000000-1999999"));
        await t.Uow.SaveChangesAsync();

        // Same (code, make, model, serial) violates the unique index.
        await t.Uow.ChassisLookups.AddAsync(Make("1000000-1999999"));
        await Assert.ThrowsAsync<DbUpdateException>(() => t.Uow.SaveChangesAsync());

        // The failed Added entry must not stay in the tracker (it would be re-inserted on every later save).
        Assert.Empty(t.Db.ChangeTracker.Entries());

        await t.Uow.ChassisLookups.AddAsync(Make("2000000-2999999"));
        await t.Uow.SaveChangesAsync();
        Assert.Equal(2, await t.Db.ChassisCodeLookups.AsNoTracking().CountAsync(c => c.ChassisCode == "DUPTEST"));
    }

    // ---------- UI-thread affinity of ExclusiveAsync ----------

    [Fact]
    public async Task ExclusiveAsync_WhenContended_ResumesOnCallersSynchronizationContext()
    {
        await using var t = TestDb.Create();
        using var ui = new SingleThreadContext();

        var holderStarted = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var holder = t.Uow.ExclusiveAsync(async () =>
        {
            holderStarted.SetResult();
            await release.Task;
        });
        await holderStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // A "UI-thread" caller has to wait for the lock; its work (which touches ObservableCollections)
        // must still start on the UI thread, not on a thread-pool thread.
        var observedThread = -1;
        var contender = ui.Run(() => t.Uow.ExclusiveAsync(() =>
        {
            observedThread = Environment.CurrentManagedThreadId;
            return Task.FromResult(0);
        }));

        await Task.Delay(200); // let the contender reach the semaphore
        release.SetResult();
        await holder.WaitAsync(TimeSpan.FromSeconds(10));
        await contender.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(ui.ThreadId, observedThread);
    }

    // ---------- helpers ----------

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

    /// <summary>Minimal single-thread message pump standing in for the WPF dispatcher.</summary>
    private sealed class SingleThreadContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Cb, object? State)> _queue = new();
        private readonly Thread _thread;

        public int ThreadId => _thread.ManagedThreadId;

        public SingleThreadContext()
        {
            _thread = new Thread(() =>
            {
                SetSynchronizationContext(this);
                foreach (var (cb, state) in _queue.GetConsumingEnumerable())
                    cb(state);
            }) { IsBackground = true, Name = "FakeUiThread" };
            _thread.Start();
        }

        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        public Task<T> Run<T>(Func<Task<T>> func)
        {
            var tcs = new TaskCompletionSource<T>();
            Post(_ =>
            {
                try
                {
                    func().ContinueWith(task =>
                    {
                        if (task.IsFaulted) tcs.SetException(task.Exception!.InnerExceptions);
                        else if (task.IsCanceled) tcs.SetCanceled();
                        else tcs.SetResult(task.Result);
                    }, TaskScheduler.Default);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }, null);
            return tcs.Task;
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }
}
