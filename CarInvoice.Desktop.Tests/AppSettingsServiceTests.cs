using CarInvoice.Core.Entities;
using CarInvoice.Data;
using CarInvoice.Desktop.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CarInvoice.Desktop.Tests;

public class AppSettingsServiceTests
{
    [Fact]
    public void Default_output_folders_use_Documents_when_available()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(docs))
        {
            Assert.Equal(AppSettingsService.GetLegacyOutputFolder(), AppSettingsService.GetDefaultOutputFolder());
            Assert.Equal(AppSettingsService.GetLegacyEcjOutputFolder(), AppSettingsService.GetDefaultEcjOutputFolder());
            return;
        }

        Assert.Equal(Path.Combine(docs, "CarInvoice", "Invoices"), AppSettingsService.GetDefaultOutputFolder());
        Assert.Equal(Path.Combine(docs, "CarInvoice", "ECJ"), AppSettingsService.GetDefaultEcjOutputFolder());
        Assert.NotEqual(AppSettingsService.GetLegacyOutputFolder(), AppSettingsService.GetDefaultOutputFolder());
    }

    [Fact]
    public void Empty_MyDocuments_falls_back_to_LocalAppData_and_OneDrive_path_is_used_as_is()
    {
        Assert.Equal(AppSettingsService.GetLegacyOutputFolder(), AppSettingsService.GetDefaultOutputFolder(""));
        Assert.Equal(AppSettingsService.GetLegacyEcjOutputFolder(), AppSettingsService.GetDefaultEcjOutputFolder("   "));

        var oneDrive = @"C:\Users\someone\OneDrive\Documents";
        Assert.Equal(Path.Combine(oneDrive, "CarInvoice", "Invoices"), AppSettingsService.GetDefaultOutputFolder(oneDrive));
        Assert.Equal(Path.Combine(oneDrive, "CarInvoice", "ECJ"), AppSettingsService.GetDefaultEcjOutputFolder(oneDrive));
    }

    [Theory]
    [InlineData(@"C:\Users\user\AppData\Local\CarInvoice\Invoices")]
    [InlineData(@"C:\Users\user\AppData\Local\CarInvoice\Invoices\")]
    [InlineData(@"c:\users\user\appdata\local\carinvoice\invoices")]
    [InlineData(@"C:/Users/user/AppData/Local/CarInvoice/Invoices")]
    public void Legacy_default_is_detected_ignoring_case_and_separators(string stored)
    {
        var legacy = @"C:\Users\user\AppData\Local\CarInvoice\Invoices";
        Assert.True(AppSettingsService.IsLegacyDefaultOutputFolder(stored, legacy));
    }

    [Fact]
    public void Custom_and_new_defaults_are_not_treated_as_legacy()
    {
        var legacy = @"C:\Users\user\AppData\Local\CarInvoice\Invoices";
        Assert.False(AppSettingsService.IsLegacyDefaultOutputFolder(@"D:\RyWorkClean\Bahria Town\WasiqInvoice\output", legacy));
        Assert.False(AppSettingsService.IsLegacyDefaultOutputFolder(@"C:\Users\user\Documents\CarInvoice\Invoices", legacy));
        Assert.False(AppSettingsService.IsLegacyDefaultOutputFolder(@"C:\Users\user\AppData\Local\CarInvoice", legacy));
        Assert.False(AppSettingsService.IsLegacyDefaultOutputFolder("", legacy));
        Assert.False(AppSettingsService.IsLegacyDefaultOutputFolder(null, legacy));
    }

    [Fact]
    public async Task Load_migrates_legacy_defaults_and_persists_them()
    {
        await using var env = await CreateDbAsync();
        env.Db.AppSettings.Add(new AppSetting { Key = "OutputFolder", Value = AppSettingsService.GetLegacyOutputFolder() });
        env.Db.AppSettings.Add(new AppSetting { Key = "EcjOutputFolder", Value = AppSettingsService.GetLegacyEcjOutputFolder() + Path.DirectorySeparatorChar });
        await env.Db.SaveChangesAsync();
        env.Db.ChangeTracker.Clear();

        var settings = new AppSettingsService(env.Db);
        await settings.LoadAsync();

        Assert.Equal(AppSettingsService.GetDefaultOutputFolder(), settings.OutputFolder);
        Assert.Equal(AppSettingsService.GetDefaultEcjOutputFolder(), settings.EcjOutputFolder);

        var storedOut = await env.Db.AppSettings.AsNoTracking().SingleAsync(s => s.Key == "OutputFolder");
        var storedEcj = await env.Db.AppSettings.AsNoTracking().SingleAsync(s => s.Key == "EcjOutputFolder");
        Assert.Equal(settings.OutputFolder, storedOut.Value);
        Assert.Equal(settings.EcjOutputFolder, storedEcj.Value);
    }

    [Fact]
    public async Task Load_leaves_custom_output_paths_alone()
    {
        var customOut = @"D:\RyWorkClean\Bahria Town\WasiqInvoice\output";
        var customEcj = @"D:\Exports\ECJ-out";
        await using var env = await CreateDbAsync();
        env.Db.AppSettings.Add(new AppSetting { Key = "OutputFolder", Value = customOut });
        env.Db.AppSettings.Add(new AppSetting { Key = "EcjOutputFolder", Value = customEcj });
        await env.Db.SaveChangesAsync();
        env.Db.ChangeTracker.Clear();

        var settings = new AppSettingsService(env.Db);
        await settings.LoadAsync();

        Assert.Equal(customOut, settings.OutputFolder);
        Assert.Equal(customEcj, settings.EcjOutputFolder);

        var storedOut = await env.Db.AppSettings.AsNoTracking().SingleAsync(s => s.Key == "OutputFolder");
        var storedEcj = await env.Db.AppSettings.AsNoTracking().SingleAsync(s => s.Key == "EcjOutputFolder");
        Assert.Equal(customOut, storedOut.Value);
        Assert.Equal(customEcj, storedEcj.Value);
    }

    [Fact]
    public async Task Load_migrates_only_the_legacy_folder_when_the_other_is_custom()
    {
        var customOut = @"D:\RyWorkClean\Bahria Town\WasiqInvoice\output";
        await using var env = await CreateDbAsync();
        env.Db.AppSettings.Add(new AppSetting { Key = "OutputFolder", Value = customOut });
        env.Db.AppSettings.Add(new AppSetting { Key = "EcjOutputFolder", Value = AppSettingsService.GetLegacyEcjOutputFolder() });
        await env.Db.SaveChangesAsync();
        env.Db.ChangeTracker.Clear();

        var settings = new AppSettingsService(env.Db);
        await settings.LoadAsync();

        Assert.Equal(customOut, settings.OutputFolder);
        Assert.Equal(AppSettingsService.GetDefaultEcjOutputFolder(), settings.EcjOutputFolder);

        var storedOut = await env.Db.AppSettings.AsNoTracking().SingleAsync(s => s.Key == "OutputFolder");
        var storedEcj = await env.Db.AppSettings.AsNoTracking().SingleAsync(s => s.Key == "EcjOutputFolder");
        Assert.Equal(customOut, storedOut.Value);
        Assert.Equal(settings.EcjOutputFolder, storedEcj.Value);
    }

    private static async Task<Env> CreateDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync();
        return new Env(db, conn);
    }

    private sealed class Env : IAsyncDisposable
    {
        public AppDbContext Db { get; }
        private readonly SqliteConnection _conn;
        public Env(AppDbContext db, SqliteConnection conn) { Db = db; _conn = conn; }
        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            await _conn.DisposeAsync();
        }
    }
}
