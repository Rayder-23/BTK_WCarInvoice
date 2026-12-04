using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using CarInvoice.Data;
using CarInvoice.Desktop.Services;
using Microsoft.Win32;

namespace CarInvoice.Desktop.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private const string InvoiceTemplateFileName = WordInvoiceGeneratorService.TemplateFileName;
    private const string EcjTemplateFileName = EcjCertificateGeneratorService.TemplateFileName;

    private readonly IUnitOfWork _uow;
    private readonly IAppSettingsService _settings;
    private readonly IJapaneseTranslationService _translator;
    private readonly IWordInvoiceGeneratorService _word;
    private readonly IEcjCertificateGeneratorService _ecjWord;
    private readonly IExcelService _excel;

    [ObservableProperty] private string _templatePath = string.Empty;
    [ObservableProperty] private string _outputFolder = string.Empty;
    [ObservableProperty] private string _ecjTemplatePath = string.Empty;
    [ObservableProperty] private string _ecjOutputFolder = string.Empty;
    [ObservableProperty] private string _backupFolder = string.Empty;
    [ObservableProperty] private string _databasePath = string.Empty;
    [ObservableProperty] private string _currency = "USD";

    /// <summary>LocalAppData\CarInvoice — database, backups, and copied templates.</summary>
    public string AppDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice");

    public bool IsInvoiceTemplateCustom => !IsAppDefaultTemplate(TemplatePath, InvoiceTemplateFileName);
    public string InvoiceTemplateLabel => IsInvoiceTemplateCustom
        ? SafeFileName(TemplatePath)
        : "Default template";

    public bool IsEcjTemplateCustom => !IsAppDefaultTemplate(EcjTemplatePath, EcjTemplateFileName);
    public string EcjTemplateLabel => IsEcjTemplateCustom
        ? SafeFileName(EcjTemplatePath)
        : "Default template";

    public string InvoiceOutputLabel => SafeFolderLabel(OutputFolder, "Invoices");
    public string EcjOutputLabel => SafeFolderLabel(EcjOutputFolder, "ECJ");

    /// <summary>Default currency for new invoices (Create Invoice can override per invoice).</summary>
    public ObservableCollection<string> Currencies { get; } = new(InvoiceCurrencies.Common);

    [ObservableProperty] private string _newChassisCode = string.Empty;
    [ObservableProperty] private string _newMake = string.Empty;
    [ObservableProperty] private string _newModel = string.Empty;
    [ObservableProperty] private int? _newEngineCc;
    [ObservableProperty] private string _newFuel = "PETROL";

    [ObservableProperty] private string _newJapanese = string.Empty;
    [ObservableProperty] private string _newEnglish = string.Empty;
    [ObservableProperty] private string _newCategory = "Grade/Spec";

    // Bank form fields — filled from BankProfiles table via LoadBankIntoForm / NewBankProfile
    [ObservableProperty] private string _bankProfileName = string.Empty;
    [ObservableProperty] private string _bankName = string.Empty;
    [ObservableProperty] private string _accountHolderName = string.Empty;
    [ObservableProperty] private string _accountNumber = string.Empty;
    [ObservableProperty] private string _branchName = string.Empty;
    [ObservableProperty] private string _branchCode = string.Empty;
    [ObservableProperty] private string _branchAddress = string.Empty;
    [ObservableProperty] private string _swiftCode = string.Empty;
    [ObservableProperty] private string _intermediaryBankName = string.Empty;
    [ObservableProperty] private string _intermediaryCountry = string.Empty;
    [ObservableProperty] private string _intermediaryBranch = string.Empty;
    [ObservableProperty] private string _intermediarySwiftCode = string.Empty;
    [ObservableProperty] private bool _bankIsDefault;
    [ObservableProperty] private BankProfile? _selectedBankProfile;

    public ObservableCollection<ChassisCodeLookup> ChassisLookups { get; } = new();
    public ObservableCollection<JapaneseTermGlossary> Glossary { get; } = new();
    public ObservableCollection<BankProfile> BankProfiles { get; } = new();

    // ── Grid filters (Settings page search boxes) ──
    [ObservableProperty] private string _chassisFilterText = string.Empty;
    [ObservableProperty] private string _glossaryFilterText = string.Empty;

    partial void OnChassisFilterTextChanged(string value) =>
        ApplyFilter(ChassisLookups, o => MatchesChassisFilter((ChassisCodeLookup)o, value));

    partial void OnGlossaryFilterTextChanged(string value) =>
        ApplyFilter(Glossary, o => MatchesGlossaryFilter((JapaneseTermGlossary)o, value));

    private static void ApplyFilter(System.Collections.IEnumerable source, Predicate<object> match)
    {
        var view = CollectionViewSource.GetDefaultView(source);
        if (view is not null)
            view.Filter = match;
    }

    internal static bool MatchesChassisFilter(ChassisCodeLookup item, string? filter) =>
        MatchesAny(filter, item.ChassisCode, item.DefaultMake, item.DefaultModel, item.SerialPrefixOrRange, item.Notes,
            item.DefaultFuelType, item.DefaultEngineCc?.ToString());

    internal static bool MatchesGlossaryFilter(JapaneseTermGlossary item, string? filter) =>
        MatchesAny(filter, item.JapaneseTerm, item.EnglishTranslation, item.Category);

    /// <summary>Every whitespace-separated word of the filter must appear in at least one field (case-insensitive).</summary>
    private static bool MatchesAny(string? filter, params string?[] fields)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        foreach (var word in filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!fields.Any(f => f is not null && f.Contains(word, StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        return true;
    }
    public ObservableCollection<string> Categories { get; } = new()
    {
        "Color", "Condition/History", "Grade/Spec", "Fuel/Transmission", "ECJ/Certificate"
    };

    public SettingsViewModel(
        IUnitOfWork uow,
        IAppSettingsService settings,
        IJapaneseTranslationService translator,
        IWordInvoiceGeneratorService word,
        IEcjCertificateGeneratorService ecjWord,
        IExcelService excel)
    {
        _uow = uow;
        _settings = settings;
        _translator = translator;
        _word = word;
        _ecjWord = ecjWord;
        _excel = excel;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            await _uow.ExclusiveAsync(async () =>
            {
                await _settings.LoadAsync();
                TemplatePath = _settings.TemplatePath;
                OutputFolder = _settings.OutputFolder;
                EcjTemplatePath = _settings.EcjTemplatePath;
                EcjOutputFolder = _settings.EcjOutputFolder;
                // App data locations are fixed — always use the LocalAppData defaults.
                BackupFolder = DatabaseInitializer.GetDefaultBackupFolder();
                DatabasePath = DatabaseInitializer.GetDefaultDatabasePath();
                Currency = AppSettingsService.NormalizeCurrency(_settings.Currency);
                NotifyWorkspaceLabels();

                ChassisLookups.Clear();
                foreach (var c in (await _uow.ChassisLookups.GetAllAsync()).OrderBy(c => c.ChassisCode))
                    ChassisLookups.Add(c);

                Glossary.Clear();
                foreach (var g in await _uow.Glossary.GetAllOrderedAsync())
                    Glossary.Add(g);

                await ReloadBanksAsync();

                StatusMessage = $"{ChassisLookups.Count} chassis codes, {Glossary.Count} glossary terms, {BankProfiles.Count} bank profiles";
            });
        }
        catch (Exception ex)
        {
            ReportError("Settings load", ex);
        }
        finally { IsBusy = false; }
    }

    private async Task ReloadBanksAsync()
    {
        BankProfiles.Clear();
        foreach (var b in await _uow.BankProfiles.GetAllOrderedAsync())
            BankProfiles.Add(b);
        SelectedBankProfile = BankProfiles.FirstOrDefault(b => b.IsDefault) ?? BankProfiles.FirstOrDefault();
        if (SelectedBankProfile is not null)
            LoadBankIntoForm(SelectedBankProfile);
    }

    partial void OnSelectedBankProfileChanged(BankProfile? value)
    {
        if (value is not null)
            LoadBankIntoForm(value);
    }

    private void LoadBankIntoForm(BankProfile b)
    {
        BankProfileName = b.ProfileName;
        BankIsDefault = b.IsDefault;
        BankName = b.BankName;
        AccountHolderName = b.AccountHolderName;
        AccountNumber = b.AccountNumber;
        BranchName = b.BranchName;
        BranchCode = b.BranchCode;
        BranchAddress = b.BranchAddress;
        SwiftCode = b.SwiftCode;
        IntermediaryBankName = b.IntermediaryBankName ?? string.Empty;
        IntermediaryCountry = b.IntermediaryCountry ?? string.Empty;
        IntermediaryBranch = b.IntermediaryBranch ?? string.Empty;
        IntermediarySwiftCode = b.IntermediarySwiftCode ?? string.Empty;
    }

    partial void OnTemplatePathChanged(string value) => NotifyWorkspaceLabels();
    partial void OnEcjTemplatePathChanged(string value) => NotifyWorkspaceLabels();
    partial void OnOutputFolderChanged(string value) => NotifyWorkspaceLabels();
    partial void OnEcjOutputFolderChanged(string value) => NotifyWorkspaceLabels();

    private void NotifyWorkspaceLabels()
    {
        OnPropertyChanged(nameof(IsInvoiceTemplateCustom));
        OnPropertyChanged(nameof(InvoiceTemplateLabel));
        OnPropertyChanged(nameof(IsEcjTemplateCustom));
        OnPropertyChanged(nameof(EcjTemplateLabel));
        OnPropertyChanged(nameof(InvoiceOutputLabel));
        OnPropertyChanged(nameof(EcjOutputLabel));
    }

    [RelayCommand]
    private Task SaveSettingsAsync() => RunSafeAsync("Saving settings", async () =>
    {
        NormalizePathFields();
        await PersistPathsAsync();
        EnsureAppTemplates();
        SetStatus("Settings saved.", StatusSeverity.Success);
    }, showBusy: true);

    [RelayCommand]
    private async Task ChooseCustomInvoiceTemplateAsync()
    {
        var path = PickDocx("Select invoice template", TemplatePath);
        if (path is null) return;

        await RunSafeAsync("Choosing invoice template", async () =>
        {
            TemplatePath = path;
            await PersistPathsAsync();
            SetStatus($"Invoice template set to {InvoiceTemplateLabel}.", StatusSeverity.Success);
        });
    }

    [RelayCommand]
    private Task UseDefaultInvoiceTemplateAsync() => RunSafeAsync("Resetting invoice template", async () =>
    {
        TemplatePath = EnsureAppTemplates().Invoice;
        await PersistPathsAsync();
        SetStatus("Invoice template reset to the app default.", StatusSeverity.Success);
    });

    [RelayCommand]
    private void OpenInvoiceTemplateFolder()
    {
        if (!IsInvoiceTemplateCustom)
        {
            StatusMessage = "Using the default invoice template — no custom file to open.";
            return;
        }

        OpenPathInExplorer(TemplatePath, selectFile: true);
    }

    [RelayCommand]
    private async Task ChooseCustomEcjTemplateAsync()
    {
        var path = PickDocx("Select ECJ certificate template", EcjTemplatePath);
        if (path is null) return;

        await RunSafeAsync("Choosing ECJ template", async () =>
        {
            EcjTemplatePath = path;
            await PersistPathsAsync();
            SetStatus($"ECJ template set to {EcjTemplateLabel}.", StatusSeverity.Success);
        });
    }

    [RelayCommand]
    private Task UseDefaultEcjTemplateAsync() => RunSafeAsync("Resetting ECJ template", async () =>
    {
        EcjTemplatePath = EnsureAppTemplates().Ecj;
        await PersistPathsAsync();
        SetStatus("ECJ template reset to the app default.", StatusSeverity.Success);
    });

    [RelayCommand]
    private void OpenEcjTemplateFolder()
    {
        if (!IsEcjTemplateCustom)
        {
            StatusMessage = "Using the default ECJ template — no custom file to open.";
            return;
        }

        OpenPathInExplorer(EcjTemplatePath, selectFile: true);
    }

    [RelayCommand]
    private async Task ChangeInvoiceOutputAsync()
    {
        var folder = PickFolder("Select invoice output folder", OutputFolder);
        if (folder is null) return;

        await RunSafeAsync("Changing invoice output folder", async () =>
        {
            OutputFolder = folder;
            await PersistPathsAsync();
            SetStatus("Invoice output folder updated.", StatusSeverity.Success);
        });
    }

    [RelayCommand]
    private void OpenInvoiceOutput() => RunSafe("Opening invoice folder", () =>
    {
        Directory.CreateDirectory(OutputFolder);
        OpenPathInExplorer(OutputFolder);
    });

    [RelayCommand]
    private async Task ChangeEcjOutputAsync()
    {
        var folder = PickFolder("Select ECJ output folder", EcjOutputFolder);
        if (folder is null) return;

        await RunSafeAsync("Changing ECJ output folder", async () =>
        {
            EcjOutputFolder = folder;
            await PersistPathsAsync();
            SetStatus("ECJ output folder updated.", StatusSeverity.Success);
        });
    }

    [RelayCommand]
    private void OpenEcjOutput() => RunSafe("Opening ECJ folder", () =>
    {
        Directory.CreateDirectory(EcjOutputFolder);
        OpenPathInExplorer(EcjOutputFolder);
    });

    [RelayCommand]
    private void OpenAppDataFolder() => RunSafe("Opening app data folder", () =>
    {
        Directory.CreateDirectory(AppDataFolder);
        Directory.CreateDirectory(BackupFolder);
        OpenPathInExplorer(AppDataFolder);
    });

    private (string Invoice, string Ecj) EnsureAppTemplates()
    {
        var templatesDir = Path.Combine(AppDataFolder, "Templates");
        var invoice = _word.EnsureDefaultTemplate(templatesDir);
        var ecj = _ecjWord.EnsureDefaultTemplate(templatesDir);
        return (invoice, ecj);
    }

    private static string? PickDocx(string title, string currentPath)
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Filter = "Word (*.docx)|*.docx",
            CheckFileExists = true
        };

        var currentDir = SafeDirectoryName(currentPath);
        if (currentDir is not null)
            dlg.InitialDirectory = currentDir;

        return dlg.ShowDialog() == true
            ? Path.GetFullPath(dlg.FileName)
            : null;
    }

    private static string? PickFolder(string title, string currentPath)
    {
        var dlg = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };

        var initial = SafeExistingDirectory(currentPath);
        if (initial is not null)
            dlg.InitialDirectory = initial;

        return dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName)
            ? Path.GetFullPath(dlg.FolderName)
            : null;
    }

    private async Task PersistPathsAsync()
    {
        NormalizePathFields();
        BackupFolder = DatabaseInitializer.GetDefaultBackupFolder();
        DatabasePath = DatabaseInitializer.GetDefaultDatabasePath();

        _settings.TemplatePath = TemplatePath;
        _settings.OutputFolder = OutputFolder;
        _settings.EcjTemplatePath = EcjTemplatePath;
        _settings.EcjOutputFolder = EcjOutputFolder;
        _settings.BackupFolder = BackupFolder;
        _settings.Currency = AppSettingsService.NormalizeCurrency(Currency);
        Currency = _settings.Currency;
        await _settings.SaveAsync();

        if (!string.IsNullOrWhiteSpace(OutputFolder))
            Directory.CreateDirectory(OutputFolder);
        if (!string.IsNullOrWhiteSpace(EcjOutputFolder))
            Directory.CreateDirectory(EcjOutputFolder);
        Directory.CreateDirectory(BackupFolder);
        NotifyWorkspaceLabels();
    }

    private void NormalizePathFields()
    {
        TemplatePath = NormalizePath(TemplatePath) ?? TemplatePath?.Trim() ?? string.Empty;
        OutputFolder = NormalizePath(OutputFolder) ?? OutputFolder?.Trim() ?? string.Empty;
        EcjTemplatePath = NormalizePath(EcjTemplatePath) ?? EcjTemplatePath?.Trim() ?? string.Empty;
        EcjOutputFolder = NormalizePath(EcjOutputFolder) ?? EcjOutputFolder?.Trim() ?? string.Empty;
        BackupFolder = DatabaseInitializer.GetDefaultBackupFolder();
    }

    private static bool IsAppDefaultTemplate(string? path, string defaultFileName)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        try
        {
            var full = Path.GetFullPath(path.Trim());
            if (!Path.GetFileName(full).Equals(defaultFileName, StringComparison.OrdinalIgnoreCase))
                return false;

            var appDataDefault = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CarInvoice", "Templates", defaultFileName));
            var shipped = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Templates", defaultFileName));
            return full.Equals(appDataDefault, StringComparison.OrdinalIgnoreCase)
                   || full.Equals(shipped, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string SafeFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "Custom template";
        try
        {
            var name = Path.GetFileName(path.Trim());
            return string.IsNullOrWhiteSpace(name) ? "Custom template" : name;
        }
        catch
        {
            return "Custom template";
        }
    }

    private static string SafeFolderLabel(string? path, string fallback)
    {
        if (string.IsNullOrWhiteSpace(path))
            return fallback;
        try
        {
            var name = Path.GetFileName(path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(name) ? fallback : name;
        }
        catch
        {
            return fallback;
        }
    }

    private static void OpenPathInExplorer(string path, bool selectFile = false)
    {
        try
        {
            if (selectFile && File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
                return;
            }

            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir))
                return;

            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            // Surface via caller StatusMessage when possible; swallow here for icon buttons.
            Debug.WriteLine($"OpenPathInExplorer failed: {ex.Message}");
        }
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    private static string? SafeDirectoryName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            var dir = Path.GetDirectoryName(path);
            return Directory.Exists(dir) ? dir : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? SafeExistingDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            var full = Path.GetFullPath(path.Trim());
            return Directory.Exists(full) ? full : SafeDirectoryName(full);
        }
        catch
        {
            return null;
        }
    }

    [RelayCommand]
    private async Task AddChassisAsync()
    {
        if (string.IsNullOrWhiteSpace(NewChassisCode)) return;
        try
        {
            await _uow.ExclusiveAsync(async () =>
            {
                var entity = new ChassisCodeLookup
                {
                    ChassisCode = NewChassisCode.Trim().ToUpperInvariant(),
                    DefaultMake = NewMake,
                    DefaultModel = NewModel,
                    DefaultEngineCc = NewEngineCc,
                    DefaultFuelType = NewFuel
                };
                await _uow.ChassisLookups.AddAsync(entity);
                await _uow.SaveChangesAsync();
                ChassisLookups.Add(entity);
                NewChassisCode = NewMake = NewModel = string.Empty;
                NewEngineCc = null;
                StatusMessage = "Chassis lookup added.";
            });
        }
        catch (Exception ex)
        {
            ReportError("Chassis add", ex);
        }
    }

    [RelayCommand]
    private async Task DeleteChassisAsync(ChassisCodeLookup? item)
    {
        if (item is null) return;
        if (!Confirm($"Delete chassis lookup {item.ChassisCode} ({item.DefaultMake} {item.DefaultModel})?\n\nYou can undo this for a few seconds."))
            return;
        try
        {
            await _uow.ExclusiveAsync(async () =>
            {
                _uow.ChassisLookups.Remove(item);
                await _uow.SaveChangesAsync();
                ChassisLookups.Remove(item);
                StatusMessage = $"Deleted chassis code {item.ChassisCode}.";
            });
            OfferUndo($"Deleted chassis code {item.ChassisCode}.", async () =>
            {
                // Same row (same Id) goes back in.
                await _uow.AtomicAsync(async () =>
                {
                    await _uow.ChassisLookups.AddAsync(item);
                    return true;
                });
                await LoadAsync();
                SetStatus($"Restored chassis code {item.ChassisCode}.", StatusSeverity.Success);
            });
        }
        catch (Exception ex)
        {
            ReportError("Chassis delete", ex);
        }
    }

    [RelayCommand]
    private async Task ExportChassisExcelAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = "ChassisCodeLookups.xlsx"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        var rows = ChassisLookups.ToList(); // snapshot on the UI thread, write the workbook off it
        await RunSafeAsync("Chassis export", async () =>
        {
            await Task.Run(() => _excel.ExportChassisLookupsAsync(rows, path));
            SetStatus($"Exported {rows.Count} chassis lookups.", StatusSeverity.Success);
        }, showBusy: true);
    }

    [RelayCommand]
    private async Task ImportChassisExcelAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx" };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        await RunCancellableImportAsync("Chassis import", async ct =>
        {
            // One exclusive unit + one transaction: either every valid row is imported or nothing is.
            var result = await _uow.AtomicAsync(() => _excel.ImportChassisLookupsAsync(path, _uow.ChassisLookups, ct), ct);
            await LoadAsync();
            ReportImport(result, "chassis lookups");
        });
    }

    [RelayCommand]
    private void DownloadChassisSample()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = "ChassisLookup_Import_Template.xlsx"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        RunSafe("Saving sample template", () =>
        {
            _excel.WriteChassisLookupSampleTemplate(dlg.FileName);
            SetStatus($"Sample template saved: {dlg.FileName}", StatusSeverity.Success);
        });
    }

    /// <summary>
    /// Import with Cancel: the workbook is parsed off the UI thread, so the Cancel button stays clickable.
    /// Cancelling rolls the whole import back (nothing is written).
    /// </summary>
    private async Task RunCancellableImportAsync(string operation, Func<CancellationToken, Task> import)
    {
        var ct = BeginCancellableOperation();
        IsBusy = true;
        try
        {
            await import(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            SetStatus($"{operation} cancelled — nothing was changed.", StatusSeverity.Warning);
        }
        catch (Exception ex)
        {
            ReportError(operation, ex);
        }
        finally
        {
            EndCancellableOperation();
            IsBusy = false;
        }
    }

    /// <summary>
    /// Status line plus, when rows were skipped / ignored, a dialog listing exactly which rows and why.
    /// </summary>
    private void ReportImport(DictionaryImportResult result, string what)
    {
        SetStatus($"{result.Summary} ({what}).", result.HasIssues ? StatusSeverity.Warning : StatusSeverity.Success);
        if (!result.HasIssues)
            return;

        Inform(
            $"{result.Summary}.{Environment.NewLine}{Environment.NewLine}{result.Details}",
            $"Import report — {what}",
            MessageBoxImage.Warning);
    }

    [RelayCommand]
    private async Task ExportGlossaryExcelAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = "JapaneseGlossary.xlsx"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        var rows = Glossary.ToList();
        await RunSafeAsync("Glossary export", async () =>
        {
            await Task.Run(() => _excel.ExportGlossaryAsync(rows, path));
            SetStatus($"Exported {rows.Count} glossary terms.", StatusSeverity.Success);
        }, showBusy: true);
    }

    [RelayCommand]
    private async Task ImportGlossaryExcelAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx" };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        await RunCancellableImportAsync("Glossary import", async ct =>
        {
            var result = await _uow.AtomicAsync(() => _excel.ImportGlossaryAsync(path, _uow.Glossary, ct), ct);
            await _translator.ReloadAsync();
            await LoadAsync();
            ReportImport(result, "glossary");
        });
    }

    [RelayCommand]
    private async Task ExportBankExcelAsync()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = "BankProfiles.xlsx"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        var rows = BankProfiles.ToList();
        await RunSafeAsync("Bank profile export", async () =>
        {
            await Task.Run(() => _excel.ExportBankProfilesAsync(rows, path));
            SetStatus($"Exported {rows.Count} bank profiles.", StatusSeverity.Success);
        }, showBusy: true);
    }

    [RelayCommand]
    private async Task ImportBankExcelAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx" };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;
        var path = dlg.FileName;
        await RunCancellableImportAsync("Bank import", async ct =>
        {
            var result = await _uow.AtomicAsync(() => _excel.ImportBankProfilesAsync(path, _uow.BankProfiles, ct), ct);
            await ReloadBanksAsync();
            ReportImport(result, "bank profiles");
        });
    }

    [RelayCommand]
    private async Task SaveBankProfileAsync()
    {
        if (string.IsNullOrWhiteSpace(BankProfileName) || string.IsNullOrWhiteSpace(BankName))
        {
            StatusMessage = "Bank profile name and bank name are required.";
            return;
        }

        try
        {
            await _uow.ExclusiveAsync(async () =>
            {
                if (BankIsDefault)
                {
                    foreach (var existing in await _uow.BankProfiles.GetAllAsync())
                    {
                        if (!existing.IsDefault) continue;
                        existing.IsDefault = false;
                        _uow.BankProfiles.Update(existing);
                    }
                }

                BankProfile entity;
                if (SelectedBankProfile is null)
                {
                    entity = new BankProfile();
                    await _uow.BankProfiles.AddAsync(entity);
                }
                else
                {
                    entity = SelectedBankProfile;
                    _uow.BankProfiles.Update(entity);
                }

                entity.ProfileName = BankProfileName.Trim();
                entity.IsDefault = BankIsDefault;
                entity.BankName = BankName.Trim();
                entity.AccountHolderName = AccountHolderName.Trim();
                entity.AccountNumber = AccountNumber.Trim();
                entity.BranchName = BranchName.Trim();
                entity.BranchCode = BranchCode.Trim();
                entity.BranchAddress = BranchAddress.Trim();
                entity.SwiftCode = SwiftCode.Trim();
                entity.IntermediaryBankName = IntermediaryBankName.Trim();
                entity.IntermediaryCountry = IntermediaryCountry.Trim();
                entity.IntermediaryBranch = IntermediaryBranch.Trim();
                entity.IntermediarySwiftCode = IntermediarySwiftCode.Trim();

                await _uow.SaveChangesAsync();
                await ReloadBanksAsync();
                SelectedBankProfile = BankProfiles.FirstOrDefault(b => b.Id == entity.Id);
                StatusMessage = $"Bank profile saved: {entity.ProfileName}";
            });
        }
        catch (Exception ex)
        {
            ReportError("Bank save", ex);
        }
    }

    [RelayCommand]
    private void NewBankProfile()
    {
        SelectedBankProfile = null;
        BankProfileName = string.Empty;
        BankIsDefault = false;
        BankName = AccountHolderName = AccountNumber = BranchName = BranchCode = string.Empty;
        BranchAddress = SwiftCode = string.Empty;
        IntermediaryBankName = IntermediaryCountry = IntermediaryBranch = IntermediarySwiftCode = string.Empty;
        StatusMessage = "New bank profile — fill fields and Save Bank Profile.";
    }

    [RelayCommand]
    private async Task DeleteBankProfileAsync(BankProfile? item)
    {
        item ??= SelectedBankProfile;
        if (item is null) return;
        if (!Confirm($"Delete bank profile \"{item.ProfileName}\"?\n\nInvoices that used it keep their printed details. You can undo this for a few seconds."))
            return;
        try
        {
            List<int> linkedInvoiceIds = new();
            await _uow.ExclusiveAsync(async () =>
            {
                // Deleting sets Invoice.BankProfileId to NULL; remember which ones so Undo can relink them.
                linkedInvoiceIds = (await _uow.Invoices.GetAllAsync())
                    .Where(i => i.BankProfileId == item.Id)
                    .Select(i => i.Id)
                    .ToList();
                _uow.BankProfiles.Remove(item);
                await _uow.SaveChangesAsync();
                await ReloadBanksAsync();
                StatusMessage = $"Bank profile deleted: {item.ProfileName}.";
            });
            OfferUndo($"Bank profile deleted: {item.ProfileName}.", async () =>
            {
                await _uow.AtomicAsync(async () =>
                {
                    if (item.IsDefault && (await _uow.BankProfiles.GetDefaultAsync()) is not null)
                        item.IsDefault = false; // another default was chosen meanwhile; keep that one
                    await _uow.BankProfiles.AddAsync(item);
                    foreach (var id in linkedInvoiceIds)
                    {
                        var invoice = await _uow.Invoices.GetByIdAsync(id);
                        if (invoice is null || invoice.BankProfileId is not null) continue;
                        invoice.BankProfileId = item.Id;
                        _uow.Invoices.Update(invoice);
                    }
                    return true;
                });
                await ReloadBanksAsync();
                SelectedBankProfile = BankProfiles.FirstOrDefault(b => b.Id == item.Id);
                SetStatus($"Restored bank profile {item.ProfileName}.", StatusSeverity.Success);
            });
        }
        catch (Exception ex)
        {
            ReportError("Bank delete", ex);
        }
    }

    [RelayCommand]
    private async Task AddGlossaryAsync()
    {
        if (string.IsNullOrWhiteSpace(NewJapanese) || string.IsNullOrWhiteSpace(NewEnglish)) return;
        try
        {
            await _uow.ExclusiveAsync(async () =>
            {
                await _translator.AddOrUpdateTermAsync(NewJapanese.Trim(), NewEnglish.Trim(), NewCategory);
                Glossary.Clear();
                foreach (var g in await _uow.Glossary.GetAllOrderedAsync())
                    Glossary.Add(g);
                NewJapanese = NewEnglish = string.Empty;
                StatusMessage = "Glossary term saved.";
            });
        }
        catch (Exception ex)
        {
            ReportError("Glossary save", ex);
        }
    }

    [RelayCommand]
    private async Task DeleteGlossaryAsync(JapaneseTermGlossary? item)
    {
        if (item is null) return;
        if (!Confirm($"Delete glossary term \"{item.JapaneseTerm}\"?\n\nYou can undo this for a few seconds."))
            return;
        try
        {
            await _uow.ExclusiveAsync(async () =>
            {
                _uow.Glossary.Remove(item);
                await _uow.SaveChangesAsync();
                Glossary.Remove(item);
                await _translator.ReloadAsync();
                StatusMessage = $"Deleted glossary term: {item.JapaneseTerm}.";
            });
            OfferUndo($"Deleted glossary term: {item.JapaneseTerm}.", async () =>
            {
                await _uow.AtomicAsync(async () =>
                {
                    await _uow.Glossary.AddAsync(item);
                    return true;
                });
                await _translator.ReloadAsync();
                await LoadAsync();
                SetStatus($"Restored glossary term {item.JapaneseTerm}.", StatusSeverity.Success);
            });
        }
        catch (Exception ex)
        {
            ReportError("Glossary delete", ex);
        }
    }

    [RelayCommand]
    private async Task BackupNowAsync() => await RunSafeAsync("Backup", async () =>
    {
        BackupFolder = DatabaseInitializer.GetDefaultBackupFolder();
        // Exclusive: no save can run in the middle of the copy.
        await _uow.ExclusiveAsync(() =>
        {
            DatabaseInitializer.BackupDatabase(DatabasePath, BackupFolder);
            return Task.CompletedTask;
        });
        SetStatus("Backup created in App Data → Backups.", StatusSeverity.Success);
    });

    /// <summary>
    /// Replace the database with a backup file. Asks first, keeps a safety copy of the current data
    /// (prerestore_*.db in Backups), then restarts the app so every screen reloads from the restored file.
    /// </summary>
    [RelayCommand]
    private async Task RestoreFromBackupAsync()
    {
        BackupFolder = DatabaseInitializer.GetDefaultBackupFolder();
        Directory.CreateDirectory(BackupFolder);
        var dlg = new OpenFileDialog
        {
            Title = "Restore CarInvoice data from a backup",
            Filter = "CarInvoice backup (*.db)|*.db|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Backup, BackupFolder)) return;
        var backupPath = dlg.FileName;

        if (!Confirm(
                $"Restore all data from this backup?\n\n{Path.GetFileName(backupPath)}  ({SafeLastWrite(backupPath)})\n\n" +
                "Invoices, customers, vehicles, lookups, glossary and bank profiles will be replaced by the backup's contents. " +
                "A safety copy of the current data is saved first (prerestore_… in Backups), so this can be reversed.\n\n" +
                "CarInvoice restarts afterwards.",
                "Restore from backup"))
            return;

        string? safetyCopy = null;
        await RunSafeAsync("Restore from backup", async () =>
        {
            safetyCopy = await _uow.ExclusiveAsync(() =>
                Task.Run(() => DatabaseInitializer.RestoreDatabase(backupPath, DatabasePath, BackupFolder)));
        }, showBusy: true);
        if (safetyCopy is null) return; // failed: RunSafeAsync already explained why; nothing was replaced

        Inform(
            $"Data restored from {Path.GetFileName(backupPath)}.\n\nThe previous data was saved as {Path.GetFileName(safetyCopy)} in Backups.\n\nCarInvoice will now restart.",
            "Restore complete");
        App.RestartApplication();
    }

    private static string SafeLastWrite(string path)
    {
        try { return File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm"); }
        catch { return "date unknown"; }
    }

    /// <summary>Opens the crash / error log in Notepad (or says there is none yet).</summary>
    [RelayCommand]
    private void OpenCrashLog() => RunSafe("Opening crash log", () =>
    {
        if (!File.Exists(CrashLog.LogPath))
        {
            SetStatus("No errors have been logged — there is no crash log yet.", StatusSeverity.Success);
            return;
        }
        try
        {
            // Explicitly Notepad: many PCs have no app registered for .log and would show "How do you want to open this file?".
            Process.Start(new ProcessStartInfo { FileName = "notepad.exe", Arguments = $"\"{CrashLog.LogPath}\"", UseShellExecute = true });
        }
        catch (Exception)
        {
            OpenPathInExplorer(CrashLog.LogPath, selectFile: true);
        }
    });
}
