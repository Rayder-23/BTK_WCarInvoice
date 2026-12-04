using CarInvoice.Core.Entities;
using CarInvoice.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace CarInvoice.Core.Tests;

/// <summary>
/// Startup schema handling (MigrateOrCreateAsync), the permanent pre-migration backup and Restore from Backup,
/// against real SQLite files with the app's AppDbContext and migrations.
/// </summary>
[Collection(nameof(DatabaseInitializerState))] // DatabaseInitializer keeps static "last result" properties
public class DatabaseMigrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "carinvoice-migrate-test-" + Guid.NewGuid().ToString("N"));

    public DatabaseMigrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static AppDbContext Open(string dbPath) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options);

    private static long Scalar(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [Fact]
    public async Task BrandNewDatabase_IsCreatedThroughMigrations_WithHistory_AndNoBackup()
    {
        var dbPath = Path.Combine(_dir, "new.db");
        var backups = Path.Combine(_dir, "Backups");
        await using (var db = Open(dbPath))
        {
            await DatabaseInitializer.MigrateOrCreateAsync(db, dbPath, createBackup: true, backups);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var all = db.Database.GetMigrations().Count();
            Assert.Equal(all, Scalar(dbPath, "SELECT COUNT(*) FROM __EFMigrationsHistory"));
        }

        Assert.True(Scalar(dbPath, "SELECT COUNT(*) FROM ChassisCodeLookups") > 0); // seed data came along
        Assert.False(DatabaseInitializer.LegacyDatabaseWithoutHistory);
        Assert.Null(DatabaseInitializer.LastPreMigrationBackup);
        Assert.False(Directory.Exists(backups) && Directory.GetFiles(backups).Length > 0);
    }

    [Fact]
    public async Task PendingMigration_TakesPermanentPreMigrationBackup_ThatRotationNeverDeletes()
    {
        var dbPath = Path.Combine(_dir, "old.db");
        var backups = Path.Combine(_dir, "Backups");
        await using (var db = Open(dbPath))
        {
            // An install from before the last two migrations.
            var first = db.Database.GetMigrations().First();
            await db.GetService<IMigrator>().MigrateAsync(first);
            Assert.NotEmpty(await db.Database.GetPendingMigrationsAsync());
        }
        SqliteConnection.ClearAllPools();

        await using (var db = Open(dbPath))
        {
            await DatabaseInitializer.MigrateOrCreateAsync(db, dbPath, createBackup: true, backups);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        }

        var pre = DatabaseInitializer.LastPreMigrationBackup;
        Assert.NotNull(pre);
        Assert.StartsWith(DatabaseInitializer.PreMigrationPrefix + "_", Path.GetFileName(pre));
        Assert.True(File.Exists(pre));
        // The pre-migration copy still has the OLD schema (1 history row).
        Assert.Equal(1L, Scalar(pre!, "SELECT COUNT(*) FROM __EFMigrationsHistory"));

        // 25 more routine backups: only 20 "carinvoice_" files are kept, the premigration copy survives.
        for (var i = 0; i < 25; i++)
            DatabaseInitializer.BackupDatabase(dbPath, backups);
        Assert.Equal(20, Directory.GetFiles(backups, DatabaseInitializer.RotatingPrefix + "_*.db").Length);
        Assert.True(File.Exists(pre));
    }

    [Fact]
    public async Task LegacyDatabaseWithoutHistory_IsLeftAlone_AndFlagged_NotRecreated()
    {
        var dbPath = Path.Combine(_dir, "legacy.db");
        await using (var db = Open(dbPath))
        {
            await db.Database.EnsureCreatedAsync(); // very old builds: tables, no __EFMigrationsHistory
            db.JapaneseTermGlossary.Add(new JapaneseTermGlossary { JapaneseTerm = "旧データ", EnglishTranslation = "old data" });
            await db.SaveChangesAsync();
        }
        SqliteConnection.ClearAllPools();

        await using (var db = Open(dbPath))
            await DatabaseInitializer.MigrateOrCreateAsync(db, dbPath, createBackup: false, Path.Combine(_dir, "B"));

        Assert.True(DatabaseInitializer.LegacyDatabaseWithoutHistory);
        Assert.Equal(1L, Scalar(dbPath, "SELECT COUNT(*) FROM JapaneseTermGlossary WHERE JapaneseTerm = '旧データ'"));
    }

    [Fact]
    public async Task FailedMigration_Throws_DatabaseMigrationException_WithBackupPath()
    {
        var dbPath = Path.Combine(_dir, "broken.db");
        var backups = Path.Combine(_dir, "Backups");
        await using (var db = Open(dbPath))
        {
            await db.GetService<IMigrator>().MigrateAsync(db.Database.GetMigrations().First());
            // Sabotage: a later migration will try to touch / create something that now conflicts.
            await db.Database.ExecuteSqlRawAsync("DROP TABLE ChassisCodeLookups");
        }
        SqliteConnection.ClearAllPools();

        await using (var db = Open(dbPath))
        {
            var ex = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                DatabaseInitializer.MigrateOrCreateAsync(db, dbPath, createBackup: true, backups));
            Assert.NotNull(ex.BackupPath);
            Assert.True(File.Exists(ex.BackupPath));
            Assert.Contains(Path.GetFileName(ex.BackupPath!), ex.Message);
        }
    }

    [Fact]
    public async Task Restore_ReplacesData_AndKeepsSafetyCopyOfCurrentData()
    {
        var dbPath = Path.Combine(_dir, "live.db");
        var backups = Path.Combine(_dir, "Backups");
        await using var db = Open(dbPath); // stays open like the app's singleton context
        await DatabaseInitializer.MigrateOrCreateAsync(db, dbPath, createBackup: false, backups);
        db.JapaneseTermGlossary.Add(new JapaneseTermGlossary { JapaneseTerm = "復元前", EnglishTranslation = "in backup" });
        await db.SaveChangesAsync();
        var backup = DatabaseInitializer.BackupDatabase(dbPath, backups);

        db.JapaneseTermGlossary.Add(new JapaneseTermGlossary { JapaneseTerm = "復元後", EnglishTranslation = "added later" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var safety = DatabaseInitializer.RestoreDatabase(backup, dbPath, backups);

        Assert.StartsWith(DatabaseInitializer.PreRestorePrefix + "_", Path.GetFileName(safety));
        Assert.Equal(1L, Scalar(dbPath, "SELECT COUNT(*) FROM JapaneseTermGlossary WHERE JapaneseTerm = '復元前'"));
        Assert.Equal(0L, Scalar(dbPath, "SELECT COUNT(*) FROM JapaneseTermGlossary WHERE JapaneseTerm = '復元後'"));
        Assert.Equal(1L, Scalar(safety, "SELECT COUNT(*) FROM JapaneseTermGlossary WHERE JapaneseTerm = '復元後'"));
        // The open context sees the restored data on its next query.
        Assert.False(await db.JapaneseTermGlossary.AnyAsync(g => g.JapaneseTerm == "復元後"));
    }

    [Fact]
    public async Task Restore_RejectsFilesThatAreNotCarInvoiceBackups_AndChangesNothing()
    {
        var dbPath = Path.Combine(_dir, "live2.db");
        var backups = Path.Combine(_dir, "Backups");
        await using (var db = Open(dbPath))
            await DatabaseInitializer.MigrateOrCreateAsync(db, dbPath, createBackup: false, backups);
        SqliteConnection.ClearAllPools();
        var before = Scalar(dbPath, "SELECT COUNT(*) FROM ChassisCodeLookups");

        var text = Path.Combine(_dir, "notes.db");
        await File.WriteAllTextAsync(text, "this is not a database");
        Assert.Throws<InvalidDataException>(() => DatabaseInitializer.RestoreDatabase(text, dbPath, backups));

        var other = Path.Combine(_dir, "other.db");
        using (var conn = new SqliteConnection($"Data Source={other};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE Foo (Id INTEGER PRIMARY KEY)";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<InvalidDataException>(() => DatabaseInitializer.RestoreDatabase(other, dbPath, backups));

        Assert.Equal(before, Scalar(dbPath, "SELECT COUNT(*) FROM ChassisCodeLookups"));
        Assert.False(Directory.Exists(backups) && Directory.GetFiles(backups, "prerestore_*").Length > 0);
    }
}

[CollectionDefinition(nameof(DatabaseInitializerState), DisableParallelization = true)]
public class DatabaseInitializerState
{
}
