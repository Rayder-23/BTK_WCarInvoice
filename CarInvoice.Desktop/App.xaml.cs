using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using CarInvoice.Data;
using CarInvoice.Desktop.Behaviors;
using CarInvoice.Desktop.Services;
using CarInvoice.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wpf.Ui;
using Wpf.Ui.Appearance;

namespace CarInvoice.Desktop;

public partial class App : Application
{
    /// <summary>Ai-iro — Primary CTA. Must override Windows system accent (often purple).</summary>
    private static readonly Color AccentAiIro = (Color)ColorConverter.ConvertFromString("#2B4C7E")!;
    private static readonly Color AccentAiIroHover = (Color)ColorConverter.ConvertFromString("#1F385E")!;
    private static readonly Color AccentRuriIro = (Color)ColorConverter.ConvertFromString("#1D5B9E")!;

    private static readonly IHost Host = Microsoft.Extensions.Hosting.Host
        .CreateDefaultBuilder()
        .ConfigureServices((_, services) =>
        {
            var dbPath = DatabaseInitializer.GetDefaultDatabasePath();
            services.AddCarInvoiceData(dbPath);

            services.AddSingleton<IAppSettingsService, AppSettingsService>();
            services.AddSingleton<MailDraftService>();

            services.AddSingleton<IChassisParserService, ChassisParserService>();
            services.AddSingleton<IJapaneseTranslationService, JapaneseTranslationService>();
            services.AddSingleton<IEmailIngestionService, EmailIngestionService>();
            services.AddSingleton<IExcelService, ExcelService>();
            services.AddSingleton<IWordInvoiceGeneratorService, WordInvoiceGeneratorService>();
            services.AddSingleton<IDictionaryLearningService, DictionaryLearningService>();
            services.AddSingleton<IEcjOcrService, EcjZoneOcrService>();
            services.AddSingleton<IEcjFreeTextTranslator, OnnxEcjFreeTextTranslator>();
            services.AddSingleton<IEcjCertificateTranslator, EcjCertificateTranslator>();
            services.AddSingleton<IEcjCertificateGeneratorService, EcjCertificateGeneratorService>();
            services.AddSingleton<IEcjCertificateService, EcjCertificateService>();

            services.AddSingleton<CreateInvoiceViewModel>();
            services.AddSingleton<EcjViewModel>();
            services.AddSingleton<VehiclesViewModel>();
            services.AddSingleton<InvoicesViewModel>();
            services.AddSingleton<SettingsViewModel>();
            services.AddSingleton<MainWindowViewModel>();
            services.AddSingleton<MainWindow>();

            services.AddSingleton<IThemeService, ThemeService>();
            services.AddSingleton<ITaskBarService, TaskBarService>();
        })
        .Build();

    public static IServiceProvider Services => Host.Services;

    // ── Single instance ──
    private const string InstanceKey = "CarInvoice-ED2EFAF6-426F-4FB2-9CD1-4CBF3EAD1D7F";
    private const string RestartedArg = "--restarted";
    private static Mutex? _instanceMutex;
    private static EventWaitHandle? _activateSignal;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// True when this is the only CarInvoice for the current Windows user. A second copy instead asks the running
    /// one to come to the front and exits — two copies would fight over the same database file.
    /// </summary>
    private bool AcquireSingleInstance(bool restarted)
    {
        _instanceMutex = new Mutex(false, $@"Local\{InstanceKey}");
        bool owned;
        try
        {
            // After "Restore from backup" the old process may still be closing: give it a moment.
            owned = _instanceMutex.WaitOne(restarted ? TimeSpan.FromSeconds(20) : TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            owned = true; // previous copy ended without releasing: ours now
        }

        _activateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{InstanceKey}-activate");
        if (!owned)
        {
            AllowSetForegroundWindow(-1); // ASFW_ANY: let the running copy take the foreground
            _activateSignal.Set();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }

        var listener = new Thread(() =>
        {
            try
            {
                while (_activateSignal.WaitOne())
                    Dispatcher.BeginInvoke(BringMainWindowToFront);
            }
            catch (ObjectDisposedException)
            {
                // app exiting
            }
        })
        { IsBackground = true, Name = "CarInvoice single-instance listener" };
        listener.Start();
        return true;
    }

    private void BringMainWindowToFront()
    {
        var window = MainWindow;
        if (window is null) return;
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        // Topmost toggle: reliably raises the window above others without keeping it pinned.
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }

    /// <summary>Starts a fresh copy (it waits for this one to exit) and closes this one. Used after a restore.</summary>
    public static void RestartApplication()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            MessageBox.Show("Please start CarInvoice again.", "CarInvoice", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            Process.Start(new ProcessStartInfo { FileName = exe, Arguments = RestartedArg, UseShellExecute = false });
        }
        Current.Shutdown();
    }

    /// <summary>
    /// Forces Shaken &amp; Washi Ai-iro onto Wpf.Ui Primary buttons so they ignore the Windows accent color.
    /// </summary>
    private static void ApplyShakenWashiAccent()
    {
        // Explicit primary/secondary/tertiary — do not call ApplySystemAccent().
        ApplicationAccentColorManager.Apply(AccentAiIro, AccentAiIro, AccentAiIroHover, AccentRuriIro);

        var theme = Host.Services.GetRequiredService<IThemeService>();
        theme.SetTheme(ApplicationTheme.Light);
        theme.SetAccent(AccentAiIro);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        if (!AcquireSingleInstance(e.Args.Contains(RestartedArg)))
        {
            Shutdown(0);
            return;
        }

        // Keep the desktop process alive on unexpected command/EF faults; surface them instead.
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            CrashLog.Write("DispatcherUnhandledException", args.Exception);
            MessageBox.Show(
                $"Unexpected error:\n\n{args.Exception.Message}\n\n{args.Exception.InnerException?.Message}\n\nDetails: {CrashLog.LogPath}",
                "CarInvoice",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            CrashLog.Write($"AppDomain.UnhandledException (terminating={args.IsTerminating})", ex);
            if (ex is null) return;
            MessageBox.Show(
                $"Unexpected error:\n\n{ex.Message}\n\n{ex.InnerException?.Message}",
                "CarInvoice",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            CrashLog.Write("TaskScheduler.UnobservedTaskException", args.Exception);
            Debug.WriteLine($"Unobserved task exception: {args.Exception}");
        };

        try
        {
            // Before any window: ComboBox wheel must not change selection when closed,
            // and must not be stolen by page ScrollViewers when the dropdown is open.
            ComboBoxWheelFix.Register();

            await Host.StartAsync();
            ApplyShakenWashiAccent();

            await DatabaseInitializer.InitializeAsync(Host.Services, createBackup: true);
            if (DatabaseInitializer.LastBackupError is not null)
                CrashLog.Write("Startup database backup failed (app continued without a new backup)", DatabaseInitializer.LastBackupError);
            if (DatabaseInitializer.LegacyDatabaseWithoutHistory)
                CrashLog.Write("Startup: database has tables but no migration history (very old install); schema left unchanged",
                    new InvalidOperationException("__EFMigrationsHistory missing; migrations were not applied."));

            var word = Host.Services.GetRequiredService<IWordInvoiceGeneratorService>();
            var ecjWord = Host.Services.GetRequiredService<IEcjCertificateGeneratorService>();
            var settings = Host.Services.GetRequiredService<IAppSettingsService>();
            await settings.LoadAsync();
            settings.Currency = AppSettingsService.NormalizeCurrency(settings.Currency);

            var appData = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice");
            var templatesDir = System.IO.Path.Combine(appData, "Templates");
            var shippedTemplates = System.IO.Path.Combine(AppContext.BaseDirectory, "Templates");
            word.EnsureDefaultTemplate(shippedTemplates);
            var template = word.EnsureDefaultTemplate(templatesDir);
            // Migrate missing / stale DefaultInvoiceTemplate.docx (e.g. old flat placeholder
            // still pointed at from a previous bin\Release path) to the managed LocalAppData copy.
            if (ShouldResetManagedTemplate(
                    settings.TemplatePath,
                    WordInvoiceGeneratorService.TemplateFileName,
                    word.IsCurrentTemplate))
                settings.TemplatePath = template;

            ecjWord.EnsureDefaultTemplate(shippedTemplates);
            var ecjTemplate = ecjWord.EnsureDefaultTemplate(templatesDir);
            if (ShouldResetManagedTemplate(
                    settings.EcjTemplatePath,
                    EcjCertificateGeneratorService.TemplateFileName,
                    ecjWord.IsCurrentTemplate))
                settings.EcjTemplatePath = ecjTemplate;

            Directory.CreateDirectory(settings.OutputFolder);
            Directory.CreateDirectory(settings.EcjOutputFolder);
            Directory.CreateDirectory(settings.BackupFolder);
            EnsureOcrModelsCopied(appData);
            await settings.SaveAsync();

            var translator = Host.Services.GetRequiredService<IJapaneseTranslationService>();
            await translator.ReloadAsync();

            var main = Host.Services.GetRequiredService<MainWindow>();
            main.Show();

            base.OnStartup(e);
        }
        catch (DatabaseMigrationException ex)
        {
            // Never run on a half-upgraded database: explain, point at the backup, and stop.
            CrashLog.Write("Startup failure: database upgrade", ex);
            MessageBox.Show(
                "CarInvoice could not upgrade its database to this version, so it will not start (your data was not changed further).\n\n" +
                $"{ex.Message}\n\n{ex.InnerException?.Message}\n\n" +
                (ex.BackupPath is null ? "" : $"A copy of the database from before the upgrade is here:\n{ex.BackupPath}\n\n") +
                $"Please send this log to support: {CrashLog.LogPath}",
                "CarInvoice — database upgrade failed",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
        catch (Exception ex)
        {
            CrashLog.Write("Startup failure", ex);
            MessageBox.Show(
                $"CarInvoice failed to start:\n\n{ex.Message}\n\n{ex.InnerException?.Message}\n\nDetails: {CrashLog.LogPath}",
                "Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Never let a shutdown problem (host already stopped, DB handle busy, ...) surface as a crash dialog
        // or a lost exception from an async void: log it and exit anyway. Bounded wait, off the UI thread.
        try
        {
            if (!Task.Run(() => Host.StopAsync()).Wait(TimeSpan.FromSeconds(5)))
                CrashLog.Write("OnExit", new TimeoutException("Host.StopAsync did not finish within 5 seconds."));
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnExit: Host.StopAsync", ex);
        }

        try
        {
            Host.Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnExit: Host.Dispose", ex);
        }

        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (Exception)
        {
            // not owned / already released: nothing to do
        }
        _instanceMutex?.Dispose();
        _activateSignal?.Dispose();

        base.OnExit(e);
    }

    /// <summary>
    /// Reset when the saved path is missing, or it still uses the managed default
    /// file name but the content is an outdated placeholder layout.
    /// Leaves truly custom templates (different file name) alone.
    /// </summary>
    private static bool ShouldResetManagedTemplate(
        string? savedPath,
        string managedFileName,
        Func<string, bool> isCurrent)
    {
        if (string.IsNullOrWhiteSpace(savedPath) || !File.Exists(savedPath))
            return true;

        var name = System.IO.Path.GetFileName(savedPath.Trim());
        if (!name.Equals(managedFileName, StringComparison.OrdinalIgnoreCase))
            return false;

        return !isCurrent(savedPath);
    }

    /// <summary>Copies RapidOCR ONNX models (Japanese) into LocalAppData.</summary>
    private static void EnsureOcrModelsCopied(string appData)
    {
        var dest = System.IO.Path.Combine(appData, "OcrModels");
        Directory.CreateDirectory(dest);
        var src = System.IO.Path.Combine(AppContext.BaseDirectory, "OcrModels");
        if (!Directory.Exists(src)) return;
        foreach (var file in Directory.GetFiles(src))
        {
            var name = System.IO.Path.GetFileName(file);
            var target = System.IO.Path.Combine(dest, name);
            if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(file).Length)
                File.Copy(file, target, overwrite: true);
        }
    }
}
