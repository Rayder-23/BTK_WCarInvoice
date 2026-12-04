using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using CarInvoice.Data;
using Microsoft.EntityFrameworkCore;

namespace CarInvoice.Desktop.Services;

public sealed class AppSettingsService : IAppSettingsService
{
    private readonly AppDbContext _db;

    public AppSettingsService(AppDbContext db)
    {
        _db = db;
        DatabasePath = DatabaseInitializer.GetDefaultDatabasePath();
        TemplatePath = Path.Combine(AppContext.BaseDirectory, "Templates", "DefaultInvoiceTemplate.docx");
        OutputFolder = GetDefaultOutputFolder();
        BackupFolder = DatabaseInitializer.GetDefaultBackupFolder();
        EcjTemplatePath = Path.Combine(AppContext.BaseDirectory, "Templates", "EcjCertificateTemplate.docx");
        EcjOutputFolder = GetDefaultEcjOutputFolder();
        Currency = "USD";
    }

    public string DatabasePath { get; private set; }
    public string TemplatePath { get; set; }
    public string OutputFolder { get; set; }
    public string BackupFolder { get; set; }
    public string Currency { get; set; }
    public string EcjTemplatePath { get; set; }
    public string EcjOutputFolder { get; set; }

    /// <summary>
    /// Documents\CarInvoice, or %LocalAppData%\CarInvoice when MyDocuments is empty
    /// (GetFolderPath may return an empty string; a OneDrive-redirected path is used as-is).
    /// </summary>
    public static string GetDocumentsDataRoot(string? myDocuments = null)
    {
        var docs = myDocuments ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(docs))
            return GetLocalAppDataRoot();
        return Path.Combine(docs, "CarInvoice");
    }

    public static string GetLocalAppDataRoot()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice");

    public static string GetDefaultOutputFolder(string? myDocuments = null)
        => Path.Combine(GetDocumentsDataRoot(myDocuments), "Invoices");

    public static string GetDefaultEcjOutputFolder(string? myDocuments = null)
        => Path.Combine(GetDocumentsDataRoot(myDocuments), "ECJ");

    public static string GetLegacyOutputFolder()
        => Path.Combine(GetLocalAppDataRoot(), "Invoices");

    public static string GetLegacyEcjOutputFolder()
        => Path.Combine(GetLocalAppDataRoot(), "ECJ");

    /// <summary>
    /// True when <paramref name="path"/> is the pre-Documents default
    /// (%LocalAppData%\CarInvoice\Invoices or \ECJ), compared case-insensitively after normalization.
    /// </summary>
    public static bool IsLegacyDefaultOutputFolder(string? path, string? legacyDefault)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(legacyDefault))
            return false;
        return string.Equals(NormalizeForCompare(path), NormalizeForCompare(legacyDefault), StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeForCompare(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length == 0)
            return string.Empty;
        if (Path.IsPathRooted(trimmed))
        {
            try { trimmed = Path.GetFullPath(trimmed); }
            catch (Exception) { /* keep trimmed */ }
        }
        return trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public Task LoadAsync(CancellationToken ct = default)
        => _db.RunSyncedAsync(async () =>
        {
            var settings = await _db.AppSettings.AsNoTracking().ToListAsync(ct);
            TemplatePath = Get(settings, nameof(TemplatePath), TemplatePath);
            BackupFolder = Get(settings, nameof(BackupFolder), BackupFolder);
            Currency = NormalizeCurrency(Get(settings, nameof(Currency), Currency));
            DatabasePath = Get(settings, nameof(DatabasePath), DatabasePath);
            EcjTemplatePath = Get(settings, nameof(EcjTemplatePath), EcjTemplatePath);

            var loadedOutput = Get(settings, nameof(OutputFolder), OutputFolder);
            var loadedEcj = Get(settings, nameof(EcjOutputFolder), EcjOutputFolder);
            var migrated = false;

            if (IsLegacyDefaultOutputFolder(loadedOutput, GetLegacyOutputFolder()))
            {
                OutputFolder = GetDefaultOutputFolder();
                migrated = true;
            }
            else
            {
                OutputFolder = loadedOutput;
            }

            if (IsLegacyDefaultOutputFolder(loadedEcj, GetLegacyEcjOutputFolder()))
            {
                EcjOutputFolder = GetDefaultEcjOutputFolder();
                migrated = true;
            }
            else
            {
                EcjOutputFolder = loadedEcj;
            }

            if (!migrated)
                return;

            await UpsertAsync(nameof(OutputFolder), OutputFolder, ct);
            await UpsertAsync(nameof(EcjOutputFolder), EcjOutputFolder, ct);
            try { await _db.SaveChangesAsync(ct); }
            finally { _db.ChangeTracker.Clear(); }
        }, ct);

    /// <summary>Trim / uppercase ISO-ish code. Empty falls back to USD. No FX conversion.</summary>
    public static string NormalizeCurrency(string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
            return "USD";
        return currency.Trim().ToUpperInvariant();
    }

    public Task SaveAsync(CancellationToken ct = default)
        => _db.RunSyncedAsync(async () =>
        {
            await UpsertAsync(nameof(TemplatePath), TemplatePath, ct);
            await UpsertAsync(nameof(OutputFolder), OutputFolder, ct);
            await UpsertAsync(nameof(BackupFolder), BackupFolder, ct);
            Currency = NormalizeCurrency(Currency);
            await UpsertAsync(nameof(Currency), Currency, ct);
            await UpsertAsync(nameof(DatabasePath), DatabasePath, ct);
            await UpsertAsync(nameof(EcjTemplatePath), EcjTemplatePath, ct);
            await UpsertAsync(nameof(EcjOutputFolder), EcjOutputFolder, ct);
            try { await _db.SaveChangesAsync(ct); }
            finally { _db.ChangeTracker.Clear(); } // also on failure: do not keep rejected rows tracked
        }, ct);

    private static string Get(List<AppSetting> settings, string key, string fallback)
        => settings.FirstOrDefault(s => s.Key == key)?.Value ?? fallback;

    private async Task UpsertAsync(string key, string value, CancellationToken ct)
    {
        var tracked = _db.AppSettings.Local.FirstOrDefault(s => s.Key == key);
        if (tracked is not null)
        {
            tracked.Value = value;
            return;
        }

        var existing = await _db.AppSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, ct);
        if (existing is null)
        {
            await _db.AppSettings.AddAsync(new AppSetting { Key = key, Value = value }, ct);
            return;
        }

        existing.Value = value;
        _db.AppSettings.Update(existing);
    }
}
