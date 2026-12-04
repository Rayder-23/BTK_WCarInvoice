using CarInvoice.Core.Entities;
using CarInvoice.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Core.Tests;

public class DatabaseBackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "carinvoice-backup-test-" + Guid.NewGuid().ToString("N"));

    public DatabaseBackupTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task Backup_IsAConsistentCopy_EvenWhileTheAppHasTheDatabaseOpen()
    {
        var dbPath = Path.Combine(_dir, "live.db");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.JapaneseTermGlossary.Add(new JapaneseTermGlossary { JapaneseTerm = "バックアップ試験", EnglishTranslation = "backup test" });
        await db.SaveChangesAsync();
        var expected = await db.JapaneseTermGlossary.CountAsync(); // context stays open (singleton, like the app)

        var backupDir = Path.Combine(_dir, "Backups");
        DatabaseInitializer.BackupDatabase(dbPath, backupDir);

        var backup = Assert.Single(Directory.GetFiles(backupDir, "carinvoice_*.db"));
        using var conn = new SqliteConnection($"Data Source={backup};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM JapaneseTermGlossary WHERE JapaneseTerm = 'バックアップ試験'";
        Assert.Equal(1L, (long)cmd.ExecuteScalar()!);
        cmd.CommandText = "SELECT COUNT(*) FROM JapaneseTermGlossary";
        Assert.Equal((long)expected, (long)cmd.ExecuteScalar()!);
    }

    [Fact]
    public async Task TwoBackupsInTheSameSecond_BothSucceed()
    {
        var dbPath = Path.Combine(_dir, "live2.db");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={dbPath}").Options;
        await using (var db = new AppDbContext(options))
            await db.Database.EnsureCreatedAsync();

        var backupDir = Path.Combine(_dir, "Backups2");
        DatabaseInitializer.BackupDatabase(dbPath, backupDir);
        DatabaseInitializer.BackupDatabase(dbPath, backupDir); // "Backup now" double-click used to throw IOException

        Assert.Equal(2, Directory.GetFiles(backupDir, "carinvoice_*.db").Length);
    }
}
