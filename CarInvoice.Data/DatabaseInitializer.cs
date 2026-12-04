using CarInvoice.Core.Seed;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarInvoice.Data;

/// <summary>
/// Ensures the local SQLite database exists, applies schema, seeds lookups,
/// and optionally creates a dated backup copy.
/// </summary>
public static class DatabaseInitializer
{
    public static string GetDefaultDatabasePath()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CarInvoice");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "carinvoice.db");
    }

    /// <summary>Set when the startup backup failed (disk full, locked, ...); null when it succeeded or was skipped.</summary>
    public static Exception? LastBackupError { get; private set; }

    public static string GetDefaultBackupFolder()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CarInvoice", "Backups");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Creates/migrates the database and seeds chassis + glossary data if empty.
    /// </summary>
    public static async Task InitializeAsync(IServiceProvider services, bool createBackup = true, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var dbPath = db.Database.GetDbConnection().DataSource;
        await MigrateOrCreateAsync(db, dbPath, createBackup, GetDefaultBackupFolder(), ct);

        // Patch missing seed rows for databases created before HasData / migrations.
        if (!await db.ChassisCodeLookups.AnyAsync(ct))
        {
            await db.ChassisCodeLookups.AddRangeAsync(SeedData.ChassisLookups, ct);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            if (!await db.ChassisCodeLookups.AnyAsync(c => c.ChassisCode == "VR2E26", ct))
            {
                var vr2 = SeedData.ChassisLookups.First(c => c.ChassisCode == "VR2E26");
                await db.ChassisCodeLookups.AddAsync(vr2, ct);
            }

            // Ensure multi-model KSP130 PROBOX exists alongside VITZ.
            if (!await db.ChassisCodeLookups.AnyAsync(
                    c => c.ChassisCode == "KSP130" && c.DefaultModel.ToUpper() == "PROBOX", ct))
            {
                var probox = SeedData.ChassisLookups.First(c =>
                    c.ChassisCode == "KSP130" &&
                    c.DefaultModel.Equals("PROBOX", StringComparison.OrdinalIgnoreCase));
                await db.ChassisCodeLookups.AddAsync(probox, ct);
            }

            await db.SaveChangesAsync(ct);
        }

        if (!await db.JapaneseTermGlossary.AnyAsync(ct))
        {
            await db.JapaneseTermGlossary.AddRangeAsync(SeedData.GlossaryTerms, ct);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            // Patch ECJ certificate terms for databases seeded before the ECJ module.
            var existing = await db.JapaneseTermGlossary
                .Select(g => g.JapaneseTerm)
                .ToListAsync(ct);
            var existingSet = existing.ToHashSet(StringComparer.Ordinal);
            var missing = SeedData.GlossaryTerms
                .Where(t => t.Category == "ECJ/Certificate" && !existingSet.Contains(t.JapaneseTerm))
                .ToList();
            if (missing.Count > 0)
            {
                await db.JapaneseTermGlossary.AddRangeAsync(missing, ct);
                await db.SaveChangesAsync(ct);
            }
        }

        await NormalizeSeedColorCasingAsync(db, ct);

        if (!await db.BankProfiles.AnyAsync(ct))
        {
            await db.BankProfiles.AddRangeAsync(SeedData.BankProfiles, ct);
            await db.SaveChangesAsync(ct);
        }
    }


    /// <summary>
    /// Rewrites seed Color glossary translations to their canonical UPPERCASE form
    /// when the stored value differs only by case. Custom wording is left unchanged.
    /// </summary>
    public static async Task<int> NormalizeSeedColorCasingAsync(AppDbContext db, CancellationToken ct = default)
    {
        var canonical = SeedData.GlossaryTerms
            .Where(t => string.Equals(t.Category, "Color", StringComparison.OrdinalIgnoreCase))
            .GroupBy(t => t.JapaneseTerm, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().EnglishTranslation, StringComparer.Ordinal);

        var rows = await db.JapaneseTermGlossary
            .Where(g => g.Category == "Color")
            .ToListAsync(ct);

        var changed = 0;
        foreach (var row in rows)
        {
            if (!canonical.TryGetValue(row.JapaneseTerm, out var wanted) || string.IsNullOrEmpty(wanted))
                continue;
            if (string.Equals(row.EnglishTranslation, wanted, StringComparison.Ordinal))
                continue;
            if (!string.Equals(row.EnglishTranslation, wanted, StringComparison.OrdinalIgnoreCase))
                continue;
            row.EnglishTranslation = wanted;
            changed++;
        }

        if (changed > 0)
            await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>
    /// Brings the schema up to date the proper way (EF migrations), for brand-new and existing databases.
    /// A migration failure is never papered over with EnsureCreated: it throws
    /// <see cref="DatabaseMigrationException"/> naming the pre-migration backup to restore.
    /// </summary>
    public static async Task MigrateOrCreateAsync(
        AppDbContext db, string dbPath, bool createBackup, string backupFolder, CancellationToken ct = default)
    {
        LastBackupError = null;
        LastPreMigrationBackup = null;
        LegacyDatabaseWithoutHistory = false;

        var existed = !string.IsNullOrWhiteSpace(dbPath) && File.Exists(dbPath) && new FileInfo(dbPath).Length > 0;
        if (createBackup && existed)
        {
            try
            {
                BackupDatabase(dbPath, backupFolder);
            }
            catch (Exception ex)
            {
                // A failed routine backup (disk full, antivirus lock) must not stop the app from opening.
                LastBackupError = ex;
            }
        }

        var hasHistory = await TableExistsAsync(db, "__EFMigrationsHistory", ct);
        var hasAppTables = await TableExistsAsync(db, "Invoices", ct);
        if (hasAppTables && !hasHistory)
        {
            // Created by EnsureCreated (very early builds / tests): there is no migration history to build on,
            // and replaying InitialCreate would fail on existing tables. Leave the schema alone; the caller logs this.
            LegacyDatabaseWithoutHistory = true;
            return;
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count == 0)
            return;

        if (hasAppTables && createBackup && existed)
        {
            try
            {
                // Permanent copy (not part of the 20-file rotation) taken right before the schema changes.
                LastPreMigrationBackup = BackupDatabase(dbPath, backupFolder, PreMigrationPrefix);
            }
            catch (Exception ex)
            {
                throw new DatabaseMigrationException(
                    "CarInvoice could not back up the database before upgrading it, so it did not upgrade. "
                    + "Free some disk space and start CarInvoice again." + Environment.NewLine + "Reason: " + ex.Message,
                    backupPath: null, ex);
            }
        }

        try
        {
            await db.Database.MigrateAsync(ct);
        }
        catch (Exception ex)
        {
            var restore = LastPreMigrationBackup is null
                ? string.Empty
                : Environment.NewLine + "Your data before the upgrade is saved in:" + Environment.NewLine + LastPreMigrationBackup
                  + Environment.NewLine + "(Settings > Restore from Backup, or copy it over carinvoice.db while CarInvoice is closed.)";
            throw new DatabaseMigrationException(
                $"CarInvoice could not upgrade its database ({string.Join(", ", pending)}). The app was stopped so nothing "
                + "is written to a half-upgraded database." + restore + Environment.NewLine + "Error: " + ex.Message,
                LastPreMigrationBackup, ex);
        }
    }

    /// <summary>Set when the database has tables but no EF migration history (left unmigrated; logged at startup).</summary>
    public static bool LegacyDatabaseWithoutHistory { get; private set; }

    /// <summary>Path of the permanent backup taken before the last migration, if one ran.</summary>
    public static string? LastPreMigrationBackup { get; private set; }

    public const string RotatingPrefix = "carinvoice";
    public const string PreMigrationPrefix = "premigration";
    public const string PreRestorePrefix = "prerestore";
    private const int RotatingBackupsKept = 20;

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
            var p = cmd.CreateParameter();
            p.ParameterName = "$name";
            p.Value = table;
            cmd.Parameters.Add(p);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Writes a consistent copy of <paramref name="databasePath"/> and returns its path.
    /// Only "carinvoice_*" copies rotate (last 20 kept); premigration_ / prerestore_ copies are permanent.
    /// </summary>
    public static string BackupDatabase(string databasePath, string? backupFolder = null, string prefix = RotatingPrefix)
    {
        if (!File.Exists(databasePath))
            throw new FileNotFoundException("Database file not found.", databasePath);
        backupFolder ??= GetDefaultBackupFolder();
        Directory.CreateDirectory(backupFolder);
        var stamp = DateTime.Now;
        var dest = Path.Combine(backupFolder, $"{prefix}_{stamp:yyyyMMdd_HHmmss}.db");
        if (File.Exists(dest)) // two backups within one second (e.g. double-clicked Backup now)
            dest = Path.Combine(backupFolder, $"{prefix}_{stamp:yyyyMMdd_HHmmss_fff}.db");

        try
        {
            // SQLite online backup: a consistent snapshot even while the app has the database open (WAL included).
            using (var source = new SqliteConnection($"Data Source={databasePath};Mode=ReadOnly;Pooling=False"))
            using (var target = new SqliteConnection($"Data Source={dest};Pooling=False"))
            {
                source.Open();
                target.Open();
                source.BackupDatabase(target);
            }
        }
        catch
        {
            // Fall back to a plain file copy (e.g. read-only media / WAL sidecar problems).
            try { if (File.Exists(dest)) File.Delete(dest); } catch { /* ignore */ }
            File.Copy(databasePath, dest, overwrite: false);
        }

        if (prefix == RotatingPrefix)
        {
            var old = Directory.GetFiles(backupFolder, RotatingPrefix + "_*.db")
                .OrderByDescending(f => f)
                .Skip(RotatingBackupsKept);
            foreach (var f in old)
            {
                try { File.Delete(f); } catch { /* ignore */ }
            }
        }

        return dest;
    }

    /// <summary>
    /// Replaces the live database contents with <paramref name="backupPath"/> after checking that it is a
    /// healthy CarInvoice database, taking a permanent "prerestore_" safety copy first. Returns the safety copy path.
    /// Uses the SQLite backup API, so it works while the app has the database open; restart afterwards.
    /// </summary>
    public static string RestoreDatabase(string backupPath, string databasePath, string? backupFolder = null)
    {
        ValidateBackupFile(backupPath);
        if (Path.GetFullPath(backupPath).Equals(Path.GetFullPath(databasePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Pick a backup file, not the live database.");

        var safety = BackupDatabase(databasePath, backupFolder, PreRestorePrefix);
        SqliteConnection.ClearAllPools();
        using (var source = new SqliteConnection($"Data Source={backupPath};Mode=ReadOnly;Pooling=False"))
        using (var target = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            source.Open();
            target.Open();
            source.BackupDatabase(target);
        }
        SqliteConnection.ClearAllPools();
        return safety;
    }

    /// <summary>Throws <see cref="InvalidDataException"/> unless the file is an intact CarInvoice database.</summary>
    public static void ValidateBackupFile(string backupPath)
    {
        if (!File.Exists(backupPath))
            throw new FileNotFoundException("Backup file not found.", backupPath);
        try
        {
            using var conn = new SqliteConnection($"Data Source={backupPath};Mode=ReadOnly;Pooling=False");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check";
            var integrity = cmd.ExecuteScalar() as string;
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The backup file is damaged ({integrity}).");
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Invoices', 'ChassisCodeLookups', 'BankProfiles')";
            if (Convert.ToInt64(cmd.ExecuteScalar()) < 3)
                throw new InvalidDataException("That file is not a CarInvoice database backup.");
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("That file is not a readable SQLite / CarInvoice database.", ex);
        }
    }

    public static IServiceCollection AddCarInvoiceData(this IServiceCollection services, string? databasePath = null)
    {
        databasePath ??= GetDefaultDatabasePath();
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);

        // Singleton DbContext is appropriate for a single-user offline desktop app.
        services.AddDbContext<AppDbContext>(
            opt => opt.UseSqlite($"Data Source={databasePath}"),
            contextLifetime: ServiceLifetime.Singleton,
            optionsLifetime: ServiceLifetime.Singleton);

        services.AddSingleton<Core.Interfaces.IUnitOfWork, Repositories.UnitOfWork>();
        services.AddSingleton<Core.Interfaces.IVehicleRepository, Repositories.VehicleRepository>();
        services.AddSingleton<Core.Interfaces.ICustomerRepository, Repositories.CustomerRepository>();
        services.AddSingleton<Core.Interfaces.IInvoiceRepository, Repositories.InvoiceRepository>();
        services.AddSingleton<Core.Interfaces.IChassisLookupRepository, Repositories.ChassisLookupRepository>();
        services.AddSingleton<Core.Interfaces.IGlossaryRepository, Repositories.GlossaryRepository>();
        services.AddSingleton<Core.Interfaces.IBankProfileRepository, Repositories.BankProfileRepository>();

        return services;
    }
}

/// <summary>Startup must stop: the database could not be brought to the current schema.</summary>
public sealed class DatabaseMigrationException : Exception
{
    public DatabaseMigrationException(string message, string? backupPath, Exception inner) : base(message, inner)
        => BackupPath = backupPath;

    /// <summary>Pre-migration backup to restore, when one was taken.</summary>
    public string? BackupPath { get; }
}
