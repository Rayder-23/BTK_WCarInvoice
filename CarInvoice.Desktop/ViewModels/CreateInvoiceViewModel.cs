using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using CarInvoice.Core.Services;
using CarInvoice.Desktop.Services;
using CarInvoice.Desktop.Views;
using Microsoft.Win32;

namespace CarInvoice.Desktop.ViewModels;

public partial class CreateInvoiceViewModel : ViewModelBase
{
    private readonly IUnitOfWork _uow;
    private readonly IChassisParserService _chassisParser;
    private readonly IJapaneseTranslationService _translator;
    private readonly IEmailIngestionService _emailIngestion;
    private readonly IExcelService _excel;
    private readonly IWordInvoiceGeneratorService _word;
    private readonly IAppSettingsService _settings;
    private readonly MailDraftService _mailDraft;
    private readonly IDictionaryLearningService _dictionaryLearning;
    private bool _suppressConsigneeMirror;
    private bool _suppressChassisLookup;
    private readonly Debouncer _chassisDebounce = new();

    /// <summary>Pause after the last keystroke before the chassis lookup runs.</summary>
    internal static TimeSpan ChassisLookupDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Asks the user to confirm the critical fields; replaceable in tests (no dialog).</summary>
    internal Func<bool> ConfirmCriticalFields { get; set; }

    [ObservableProperty] private string _rawSourceText = string.Empty;
    [ObservableProperty] private string _chassisCode = string.Empty;
    [ObservableProperty] private string _chassisNumber = string.Empty;
    [ObservableProperty] private string _lookupBadge = "Enter chassis to auto-lookup";
    [ObservableProperty] private string? _duplicateWarning;
    [ObservableProperty] private bool _hasDuplicate;

    [ObservableProperty] private string? _stockNumber;
    [ObservableProperty] private string _make = string.Empty;
    [ObservableProperty] private string _model = string.Empty;
    [ObservableProperty] private string? _gradeTrim;
    [ObservableProperty] private int _manufacturingYear = DateTime.Today.Year;
    [ObservableProperty] private int? _engineCapacityCc;
    [ObservableProperty] private string? _engineNumber;
    [ObservableProperty] private string? _exteriorColor;
    [ObservableProperty] private string _fuelType = "PETROL";
    [ObservableProperty] private string _transmission = "Automatic";
    [ObservableProperty] private int _mileage;
    [ObservableProperty] private string _mileageUnit = "KM";
    [ObservableProperty] private int? _doors;
    [ObservableProperty] private string _condition = "USED";
    [ObservableProperty] private string _steering = "RHD";
    [ObservableProperty] private int? _seats;
    [ObservableProperty] private string? _bodyType;
    [ObservableProperty] private int? _unladenWeightKg;
    [ObservableProperty] private string? _auctionGrade;
    [ObservableProperty] private string? _historyNotes;

    [ObservableProperty] private string _invoiceNumber = string.Empty;
    [ObservableProperty] private DateTime _invoiceDate = DateTime.Today;
    [ObservableProperty] private string? _destinationPort;
    [ObservableProperty] private string? _destinationCountry;
    [ObservableProperty] private string _tradeTerm = "C & F";

    [ObservableProperty] private string _customerName = string.Empty;
    [ObservableProperty] private string? _companyName;
    [ObservableProperty] private string _customerPhone = string.Empty;
    [ObservableProperty] private string _customerEmail = string.Empty;
    [ObservableProperty] private string _customerAddress = string.Empty;
    [ObservableProperty] private string? _taxOrNationalId;
    [ObservableProperty] private bool _isConsigneeSameAsCustomer = true;
    [ObservableProperty] private string _consigneeName = string.Empty;
    [ObservableProperty] private string _consigneeAddress = string.Empty;

    [ObservableProperty] private decimal _priceAmount;
    [ObservableProperty] private decimal _taxAmount;
    [ObservableProperty] private decimal _additionalFees;
    [ObservableProperty] private decimal _totalAmount;
    [ObservableProperty] private string _currency = "USD";
    [ObservableProperty] private string _paymentMethod = "Cash";
    [ObservableProperty] private string? _invoiceNotes;
    [ObservableProperty] private string? _lastGeneratedPath;

    [ObservableProperty] private BankProfile? _selectedBankProfile;

    [ObservableProperty] private bool _requiresModelSelection;
    [ObservableProperty] private string? _verificationPrompt;
    [ObservableProperty] private bool _chassisCodeWarning;
    [ObservableProperty] private bool _chassisNumberWarning;
    [ObservableProperty] private bool _customerNameWarning;
    [ObservableProperty] private bool _colorFieldWarning;
    [ObservableProperty] private bool _yearFieldWarning;
    [ObservableProperty] private bool _mileageFieldWarning;
    [ObservableProperty] private bool _priceFieldWarning;
    [ObservableProperty] private bool _showGenerationActions;

    /// <summary>Windows path — bind with PathTextStyle / PathToolTipStyle.</summary>
    public string? LastGeneratedPathDisplay =>
        string.IsNullOrWhiteSpace(LastGeneratedPath)
            ? null
            : Path.GetFullPath(LastGeneratedPath);

    public ObservableCollection<string> FuelTypes { get; } = new() { "PETROL", "HYBRID", "DIESEL", "EV" };
    public ObservableCollection<string> Transmissions { get; } = new() { "Automatic", "CVT", "Manual" };
    public ObservableCollection<string> MileageUnits { get; } = new() { "KM", "MILES" };
    public ObservableCollection<string> Conditions { get; } = new() { "USED", "NEW" };
    public ObservableCollection<string> SteeringOptions { get; } = new() { "RHD", "LHD" };
    public ObservableCollection<string> TradeTerms { get; } = new() { "C & F", "FOB", "CIF" };
    public ObservableCollection<string> Currencies { get; } = new(InvoiceCurrencies.Common);
    public ObservableCollection<string> BodyTypes { get; } = new()
    {
        "SEDAN", "HATCHBACK", "SUV", "VAN", "MINI BUS", "WAGON", "TRUCK", "COUPE"
    };
    /// <summary>Filled from JapaneseTermGlossary (Color category) — not a hardcoded palette.</summary>
    public ObservableCollection<string> ColorSuggestions { get; } = new();
    public ObservableCollection<BankProfile> BankProfiles { get; } = new();
    public ObservableCollection<ChassisModelOption> ChassisModelOptions { get; } = new();

    /// <summary>Backward-compatible alias used by older bindings.</summary>
    public decimal SalePrice
    {
        get => PriceAmount;
        set => PriceAmount = value;
    }

    public CreateInvoiceViewModel(
        IUnitOfWork uow,
        IChassisParserService chassisParser,
        IJapaneseTranslationService translator,
        IEmailIngestionService emailIngestion,
        IExcelService excel,
        IWordInvoiceGeneratorService word,
        IAppSettingsService settings,
        MailDraftService mailDraft,
        IDictionaryLearningService dictionaryLearning)
    {
        _uow = uow;
        _chassisParser = chassisParser;
        _translator = translator;
        _emailIngestion = emailIngestion;
        _excel = excel;
        _word = word;
        _settings = settings;
        _mailDraft = mailDraft;
        _dictionaryLearning = dictionaryLearning;
        ConfirmCriticalFields = ConfirmCriticalFieldsDialog;
        ApplyDefaultCurrencyFromSettings(force: true);
        _ = RefreshFromDataStoresAsync();
    }

    /// <summary>Reload currency, bank profiles, and glossary-backed suggestions from DB/settings.</summary>
    public Task RefreshFromDataStoresAsync() => RunSafeAsync("Refreshing lists", async () =>
    {
        await _settings.LoadAsync();
        // Keep the currency the user already picked on this form; only seed if empty
        ApplyDefaultCurrencyFromSettings(force: false);
        await LoadBankProfilesAsync();
        await LoadColorSuggestionsAsync();
    });

    [RelayCommand]
    private Task LoadBankProfilesAsync() => RunSafeAsync("Loading bank profiles", async () =>
    {
        BankProfiles.Clear();
        foreach (var profile in await _uow.BankProfiles.GetAllOrderedAsync())
            BankProfiles.Add(profile);
        SelectedBankProfile ??= BankProfiles.FirstOrDefault(b => b.IsDefault) ?? BankProfiles.FirstOrDefault();
    });

    private async Task LoadColorSuggestionsAsync()
    {
        var existing = ColorSuggestions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fromGlossary = (await _uow.Glossary.GetAllOrderedAsync())
            .Where(g => string.Equals(g.Category, "Color", StringComparison.OrdinalIgnoreCase))
            .Select(g => g.EnglishTranslation?.Trim())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Cast<string>()
            .Select(t => t.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase);

        foreach (var color in fromGlossary)
        {
            if (existing.Contains(color)) continue;
            ColorSuggestions.Add(color);
            existing.Add(color);
        }

        // Auction-sheet abbreviation often used in source emails
        if (!existing.Contains("CON"))
            ColorSuggestions.Add("CON");
    }

    partial void OnPriceAmountChanged(decimal value)
    {
        RecalcTotal();
        if (value > 0) PriceFieldWarning = false;
        RefreshVerificationPrompt();
    }

    partial void OnTaxAmountChanged(decimal value) => RecalcTotal();
    partial void OnAdditionalFeesChanged(decimal value) => RecalcTotal();
    partial void OnExteriorColorChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) ColorFieldWarning = false;
        RefreshVerificationPrompt();
    }

    partial void OnManufacturingYearChanged(int value)
    {
        if (value > 1950) YearFieldWarning = false;
        RefreshVerificationPrompt();
    }

    partial void OnMileageChanged(int value)
    {
        if (value > 0) MileageFieldWarning = false;
        RefreshVerificationPrompt();
    }

    partial void OnChassisCodeChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) ChassisCodeWarning = false;
        RefreshVerificationPrompt();
        ScheduleChassisLookup();
    }

    partial void OnChassisNumberChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) ChassisNumberWarning = false;
        RefreshVerificationPrompt();
        ScheduleChassisLookup();
    }

    partial void OnCustomerNameChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) CustomerNameWarning = false;
        RefreshVerificationPrompt();
        if (IsConsigneeSameAsCustomer && !_suppressConsigneeMirror)
            ConsigneeName = value;
    }

    private void RecalcTotal() => TotalAmount = PriceAmount + TaxAmount + AdditionalFees;

    private void RefreshVerificationPrompt()
    {
        if (!ChassisCodeWarning && !ChassisNumberWarning && !CustomerNameWarning
            && !ColorFieldWarning && !YearFieldWarning && !MileageFieldWarning && !PriceFieldWarning)
            VerificationPrompt = null;
    }

    partial void OnCustomerAddressChanged(string value)
    {
        if (IsConsigneeSameAsCustomer && !_suppressConsigneeMirror)
            ConsigneeAddress = value;
    }

    partial void OnIsConsigneeSameAsCustomerChanged(bool value)
    {
        if (!value) return;
        _suppressConsigneeMirror = true;
        ConsigneeName = CustomerName;
        ConsigneeAddress = CustomerAddress;
        _suppressConsigneeMirror = false;
    }

    /// <summary>Typing in the chassis fields: wait ~300 ms of quiet, and drop any lookup still running.</summary>
    private void ScheduleChassisLookup()
    {
        if (_suppressChassisLookup) return;
        _ = DebouncedChassisLookupAsync();
    }

    private async Task DebouncedChassisLookupAsync()
    {
        var (proceed, token) = await _chassisDebounce.WaitAsync(ChassisLookupDelay);
        if (proceed)
            await LookupChassisCoreAsync(token);
    }

    /// <summary>Explicit lookup (button / command): runs now and supersedes any pending one.</summary>
    [RelayCommand]
    private Task LookupChassisAsync() => LookupChassisCoreAsync(_chassisDebounce.Restart());

    private async Task LookupChassisCoreAsync(CancellationToken ct)
    {
        if (_suppressChassisLookup) return;

        var raw = $"{ChassisCode} {ChassisNumber}".Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            LookupBadge = "Enter chassis to auto-lookup";
            HasDuplicate = false;
            DuplicateWarning = null;
            RequiresModelSelection = false;
            ChassisModelOptions.Clear();
            return;
        }

        // Runs fire-and-forget from the chassis fields' change handlers: errors must land in the status bar/log.
        await RunSafeAsync("Chassis lookup", async () =>
        {
            try
            {
                await _uow.ExclusiveAsync(() => ApplyChassisLookupAsync(raw, ct), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // superseded by a newer keystroke: not an error
            }
        });
    }

    private async Task ApplyChassisLookupAsync(string raw, CancellationToken ct)
    {
        {
            var result = await _chassisParser.ParseAsync(raw, ct);
            if (ct.IsCancellationRequested) return; // a newer lookup owns the form now
            _suppressChassisLookup = true;
            try
            {
                if (!string.IsNullOrWhiteSpace(result.ChassisCode) && string.IsNullOrWhiteSpace(ChassisCode))
                    ChassisCode = result.ChassisCode;
                if (!string.IsNullOrWhiteSpace(result.ChassisNumber) && string.IsNullOrWhiteSpace(ChassisNumber))
                    ChassisNumber = result.ChassisNumber;
            }
            finally { _suppressChassisLookup = false; }

            ChassisModelOptions.Clear();
            RequiresModelSelection = result.RequiresModelSelection;

            if (result.RequiresModelSelection)
            {
                foreach (var match in result.Lookup.Matches)
                {
                    ChassisModelOptions.Add(new ChassisModelOption
                    {
                        Lookup = match,
                        DisplayLabel = match.DisplayLabel,
                        IsRecommended = result.Lookup.RecommendedMatch is not null
                                        && match.Id == result.Lookup.RecommendedMatch.Id
                    });
                }

                LookupBadge = $"{result.Lookup.Matches.Count} models for {result.ChassisCode}";
            }
            else if (!string.IsNullOrWhiteSpace(result.SuggestedMake))
            {
                ApplyLookupDefaults(result.SuggestedMake!, result.SuggestedModel, result.SuggestedEngineCc,
                    result.SuggestedFuelType, result.SuggestedBodyType, result.SuggestedDoors,
                    result.SuggestedSeats, result.SuggestedEngineNumber);
                LookupBadge = $"✓ {result.SuggestedMake} {result.SuggestedModel}";
            }
            else
            {
                LookupBadge = "No chassis code match in lookup table";
            }

            HasDuplicate = result.IsDuplicate;
            DuplicateWarning = result.DuplicateWarning;
            if (result.ExistingVehicle is not null && string.IsNullOrWhiteSpace(HistoryNotes))
                HistoryNotes = result.ExistingVehicle.HistoryNotes;
        }
    }

    [RelayCommand]
    private void SelectChassisModel(ChassisModelOption? option)
    {
        if (option?.Lookup is null) return;
        var l = option.Lookup;
        ApplyLookupDefaults(l.DefaultMake, l.DefaultModel, l.DefaultEngineCc, l.DefaultFuelType,
            l.DefaultBodyType, l.DefaultDoors, l.DefaultSeats, l.DefaultEngineNumber, force: true);
        RequiresModelSelection = false;
        ChassisModelOptions.Clear();
        LookupBadge = $"✓ {l.DefaultMake} {l.DefaultModel}";
        StatusMessage = $"Selected model: {l.DisplayLabel}";
    }

    private void ApplyLookupDefaults(
        string make,
        string? model,
        int? engineCc,
        string? fuel,
        string? body,
        int? doors,
        int? seats,
        string? engineNo,
        bool force = false)
    {
        if (force || string.IsNullOrWhiteSpace(Make)) Make = make;
        if (force || string.IsNullOrWhiteSpace(Model)) Model = model ?? Model;
        if (force || EngineCapacityCc is null) EngineCapacityCc = engineCc;
        if (force || string.IsNullOrWhiteSpace(FuelType) || FuelType is "Petrol" or "PETROL")
            FuelType = fuel ?? FuelType;
        if (force || string.IsNullOrWhiteSpace(BodyType)) BodyType = body;
        if (force || Doors is null) Doors = doors;
        if (force || Seats is null) Seats = seats;
        if (force || string.IsNullOrWhiteSpace(EngineNumber)) EngineNumber = engineNo;
        RememberSuggestion(BodyTypes, body);
        RememberSuggestion(FuelTypes, fuel);
    }

    private static void RememberSuggestion(ObservableCollection<string> list, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (list.Any(x => x.Equals(value, StringComparison.OrdinalIgnoreCase))) return;
        list.Add(value);
    }

    [RelayCommand]
    private async Task PasteEmailTextAsync()
    {
        try
        {
            IsBusy = true;
            if (!Clipboard.ContainsText())
            {
                StatusMessage = "Clipboard is empty — open the email anywhere (Outlook, Gmail, webmail), select all (Ctrl+A), copy (Ctrl+C), then click Paste Email Text.";
                return;
            }

            var text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text))
            {
                StatusMessage = "Clipboard text is empty.";
                return;
            }

            var result = await _emailIngestion.ParsePlainTextAsync(text);
            ApplyExtracted(result.Extracted, result.BodyText);
            StatusMessage = "Pasted email text parsed — chassis lookup & JP→EN applied.";
        }
        catch (Exception ex)
        {
            ReportError("Pasting email text", ex);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DropMessageFileAsync()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Email files (*.msg;*.eml)|*.msg;*.eml|All files (*.*)|*.*",
            Title = "Select .msg or .eml file"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Email)) return;

        try
        {
            IsBusy = true;
            var result = await _emailIngestion.ParseMessageFileAsync(dlg.FileName);
            ApplyExtracted(result.Extracted, result.BodyText);
            if (!string.IsNullOrWhiteSpace(result.SenderEmail) && string.IsNullOrWhiteSpace(CustomerEmail))
                CustomerEmail = result.SenderEmail;
            StatusMessage = $"Parsed {System.IO.Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            ReportError("Reading email file", ex);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task ImportExcelRowAsync()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            Title = "Import vehicle stock sheet"
        };
        if (!FileDialogs.Show(dlg, FileDialogs.Excel)) return;

        try
        {
            IsBusy = true;
            var rows = await _excel.ImportVehiclesAsync(dlg.FileName);
            if (rows.Count == 0)
            {
                StatusMessage = "No vehicle rows found.";
                return;
            }
            ApplyExtracted(rows[0], string.Join(Environment.NewLine, rows.Select(r =>
                $"{r.ChassisCode}-{r.ChassisNumber} {r.Make} {r.Model} {r.Color} {r.Mileage}")));
            StatusMessage = $"Imported first of {rows.Count} row(s) from Excel.";
        }
        catch (Exception ex)
        {
            ReportError("Excel import", ex);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void ClearForm()
    {
        RawSourceText = string.Empty;
        ChassisCode = ChassisNumber = Make = Model = string.Empty;
        StockNumber = GradeTrim = EngineNumber = ExteriorColor = AuctionGrade = HistoryNotes = null;
        BodyType = DestinationPort = DestinationCountry = InvoiceNotes = null;
        EngineCapacityCc = Doors = Seats = UnladenWeightKg = null;
        ManufacturingYear = DateTime.Today.Year;
        InvoiceDate = DateTime.Today;
        InvoiceNumber = string.Empty;
        Mileage = 0;
        FuelType = "PETROL";
        Transmission = "Automatic";
        MileageUnit = "KM";
        Condition = "USED";
        Steering = "RHD";
        TradeTerm = "C & F";
        CustomerName = CustomerPhone = CustomerEmail = CustomerAddress = string.Empty;
        CompanyName = TaxOrNationalId = null;
        IsConsigneeSameAsCustomer = true;
        ConsigneeName = ConsigneeAddress = string.Empty;
        PriceAmount = TaxAmount = AdditionalFees = 0;
        ApplyDefaultCurrencyFromSettings(force: true);
        LookupBadge = "Enter chassis to auto-lookup";
        HasDuplicate = false;
        DuplicateWarning = null;
        RequiresModelSelection = false;
        ChassisModelOptions.Clear();
        ClearVerificationWarnings();
        LastGeneratedPath = null;
        ShowGenerationActions = false;
        OnPropertyChanged(nameof(LastGeneratedPathDisplay));
        SelectedBankProfile = BankProfiles.FirstOrDefault(b => b.IsDefault) ?? BankProfiles.FirstOrDefault();
        SetStatus("Form cleared — ready for manual entry.", StatusSeverity.Neutral);
    }

    [RelayCommand]
    private async Task TranslateJapaneseAsync()
    {
        if (string.IsNullOrWhiteSpace(RawSourceText)) return;
        await RunSafeAsync("Translation", async () =>
        {
            RawSourceText = await _translator.TranslateAsync(RawSourceText, keepOriginalInParentheses: true);
            if (!string.IsNullOrWhiteSpace(HistoryNotes))
                HistoryNotes = await _translator.TranslateAsync(HistoryNotes, true);
            if (!string.IsNullOrWhiteSpace(ExteriorColor))
                ExteriorColor = await _translator.TranslateAsync(ExteriorColor, false);
            StatusMessage = "Japanese terms translated.";
        }, showBusy: true);
    }

    [RelayCommand]
    private async Task SaveDraftAsync()
    {
        try
        {
            IsBusy = true;
            if (string.IsNullOrWhiteSpace(ChassisNumber) || string.IsNullOrWhiteSpace(CustomerName))
            {
                ChassisNumberWarning = string.IsNullOrWhiteSpace(ChassisNumber);
                CustomerNameWarning = string.IsNullOrWhiteSpace(CustomerName);
                SetStatus("Chassis Number and Customer Name are required to save a draft.", StatusSeverity.Warning);
                return;
            }

            // Customer, vehicle and invoice are written in one transaction (all or nothing).
            var (_, _, invoice) = await _uow.AtomicAsync(() => BuildInvoiceGraphAsync(isDraft: true));
            InvoiceNumber = invoice.InvoiceNumber;
            var learned = await LearnDictionariesAsync();
            SetStatus(
                string.IsNullOrWhiteSpace(learned)
                    ? $"Draft saved: {invoice.InvoiceNumber}"
                    : $"Draft saved: {invoice.InvoiceNumber} · {learned}",
                StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            CrashLog.Write("CreateInvoiceViewModel: Save", ex);
            SetStatus($"Save failed: {FormatException(ex)}", StatusSeverity.Error);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task GenerateWordDocAsync() => await GenerateWordCoreAsync(openAfter: false);

    [RelayCommand]
    private async Task GenerateAndOpenAsync() => await GenerateWordCoreAsync(openAfter: true);

    private async Task GenerateWordCoreAsync(bool openAfter)
    {
        try
        {
            if (!ValidateRequiredFieldsForGenerate())
                return;

            if (!ConfirmCriticalFields())
            {
                ShowGenerationActions = false;
                SetStatus("Generation cancelled — edit the highlighted details and try again.", StatusSeverity.Warning);
                return;
            }

            IsBusy = true;
            var bank = SelectedBankProfile
                       ?? await _uow.BankProfiles.GetDefaultAsync()
                       ?? BankProfiles.FirstOrDefault();
            var templatePath = _settings.TemplatePath;
            var outputFolder = _settings.OutputFolder;

            // The document is generated INSIDE the transaction and the rows are saved only after it exists:
            // a failed generation commits nothing (no orphan invoice, no used-up invoice number).
            string? path = null;
            Invoice invoice;
            try
            {
                (_, _, invoice) = await _uow.AtomicAsync(async () =>
                {
                    var graph = await BuildInvoiceGraphAsync(isDraft: false);
                    var request = BuildGenerationRequest(graph.invoice, graph.customer, graph.vehicle, bank);
                    path = await _word.GenerateAsync(request, templatePath, outputFolder, openAfter: false);
                    graph.invoice.GeneratedDocPath = path;
                    return graph;
                });
            }
            catch
            {
                // Document written but the save failed: remove it so no file claims an invoice number that does not exist.
                TryDeleteFile(path);
                throw;
            }

            InvoiceNumber = invoice.InvoiceNumber;
            LastGeneratedPath = path;
            OnPropertyChanged(nameof(LastGeneratedPathDisplay));
            var learned = await LearnDictionariesAsync();
            SetStatus(
                string.IsNullOrWhiteSpace(learned)
                    ? "Invoice generated successfully."
                    : $"Invoice generated successfully · {learned}",
                StatusSeverity.Success);
            ShowGenerationActions = true;
            if (openAfter && path is not null)
                RunSafe("Opening invoice", () => Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }));
        }
        catch (Exception ex)
        {
            ShowGenerationActions = false;
            CrashLog.Write("CreateInvoiceViewModel: Generate", ex);
            SetStatus($"Generate failed: {FormatException(ex)}", StatusSeverity.Error);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenGeneratedInvoice()
    {
        if (string.IsNullOrWhiteSpace(LastGeneratedPath) || !File.Exists(LastGeneratedPath))
        {
            SetStatus("Invoice file not found.", StatusSeverity.Warning);
            ShowGenerationActions = false;
            return;
        }

        RunSafe("Opening invoice", () => Process.Start(new ProcessStartInfo
        {
            FileName = LastGeneratedPath,
            UseShellExecute = true
        }));
    }

    [RelayCommand]
    private void OpenGeneratedFolder()
    {
        if (string.IsNullOrWhiteSpace(LastGeneratedPath) || !File.Exists(LastGeneratedPath))
        {
            SetStatus("Invoice file not found.", StatusSeverity.Warning);
            ShowGenerationActions = false;
            return;
        }

        RunSafe("Opening folder", () => Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{LastGeneratedPath}\"",
            UseShellExecute = true
        }));
    }

    /// <summary>
    /// Highlights every missing required field and blocks generation until they are filled.
    /// </summary>
    private bool ValidateRequiredFieldsForGenerate()
    {
        ChassisCodeWarning = string.IsNullOrWhiteSpace(ChassisCode);
        ChassisNumberWarning = string.IsNullOrWhiteSpace(ChassisNumber);
        CustomerNameWarning = string.IsNullOrWhiteSpace(CustomerName);
        ColorFieldWarning = string.IsNullOrWhiteSpace(ExteriorColor);
        YearFieldWarning = ManufacturingYear <= 1950;
        MileageFieldWarning = Mileage <= 0;
        PriceFieldWarning = PriceAmount <= 0;

        var missing = new List<string>();
        if (ChassisCodeWarning) missing.Add("Chassis Code");
        if (ChassisNumberWarning) missing.Add("Chassis Number");
        if (CustomerNameWarning) missing.Add("Customer Name");
        if (ColorFieldWarning) missing.Add("Color");
        if (YearFieldWarning) missing.Add("Year");
        if (MileageFieldWarning) missing.Add("Odometer");
        if (PriceFieldWarning) missing.Add("Price");

        if (missing.Count > 0)
        {
            VerificationPrompt =
                $"Please fill the highlighted required fields before generating: {string.Join(", ", missing)}.";
            ShowGenerationActions = false;
            SetStatus(VerificationPrompt, StatusSeverity.Warning);
            return false;
        }

        // Filled in, but is it plausible? Per-field format checks.
        var problems = new List<string>();
        if (InvoiceFieldValidator.ValidateChassisCode(ChassisCode) is { } codeProblem)
        {
            ChassisCodeWarning = true;
            problems.Add(codeProblem);
        }
        if (InvoiceFieldValidator.ValidateChassisNumber(ChassisNumber) is { } numberProblem)
        {
            ChassisNumberWarning = true;
            problems.Add(numberProblem);
        }
        if (InvoiceFieldValidator.ValidatePrice(PriceAmount) is { } priceProblem)
        {
            PriceFieldWarning = true;
            problems.Add(priceProblem);
        }

        if (problems.Count > 0)
        {
            VerificationPrompt = "Please check the highlighted fields: " + string.Join(" ", problems);
            ShowGenerationActions = false;
            SetStatus(VerificationPrompt, StatusSeverity.Warning);
            return false;
        }

        ClearVerificationWarnings();
        return true;
    }

    private void ClearVerificationWarnings()
    {
        ChassisCodeWarning = ChassisNumberWarning = CustomerNameWarning = false;
        ColorFieldWarning = YearFieldWarning = MileageFieldWarning = PriceFieldWarning = false;
        VerificationPrompt = null;
    }

    private bool ConfirmCriticalFieldsDialog()
    {
        Currency = AppSettingsService.NormalizeCurrency(Currency);
        EnsureCurrencyInList(Currency);
        var priceText =
            $"{Currency} {PriceAmount.ToString("N0", CultureInfo.InvariantCulture)}";

        var dialog = new InvoiceVerificationDialog(
            chassis: $"{ChassisCode}-{ChassisNumber}".Trim('-'),
            makerModel: $"{Make} {Model}".Trim(),
            color: ExteriorColor ?? string.Empty,
            year: ManufacturingYear.ToString(CultureInfo.InvariantCulture),
            odometer: $"{Mileage.ToString("N0", CultureInfo.InvariantCulture)} {MileageUnit}",
            price: priceText,
            tradeTerm: TradeTerm);

        dialog.Owner = Application.Current.MainWindow;
        return dialog.ShowDialog() == true && dialog.Confirmed;
    }

    /// <summary>
    /// Settings currency is the default for new/cleared invoices only.
    /// Per-invoice choice on this form is never overwritten by settings.
    /// </summary>
    private void ApplyDefaultCurrencyFromSettings(bool force)
    {
        var defaults = AppSettingsService.NormalizeCurrency(_settings.Currency);
        EnsureCurrencyInList(defaults);
        if (force || string.IsNullOrWhiteSpace(Currency))
            Currency = defaults;
        else
        {
            Currency = AppSettingsService.NormalizeCurrency(Currency);
            EnsureCurrencyInList(Currency);
        }
    }

    private void EnsureCurrencyInList(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return;
        if (!Currencies.Any(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)))
            Currencies.Insert(0, code);
    }

    private async Task<string?> LearnDictionariesAsync()
    {
        try
        {
            var result = await _dictionaryLearning.LearnFromInvoiceAsync(
                ChassisCode, Make, Model, EngineCapacityCc, BodyType, Doors, Seats, FuelType,
                EngineNumber, ChassisNumber, ExteriorColor, HistoryNotes, RawSourceText);
            RememberSuggestion(ColorSuggestions, string.IsNullOrWhiteSpace(ExteriorColor) ? ExteriorColor : ExteriorColor.Trim().ToUpperInvariant());
            RememberSuggestion(BodyTypes, BodyType);
            RememberSuggestion(FuelTypes, FuelType);
            return result.StatusMessage;
        }
        catch
        {
            return null;
        }
    }

    [RelayCommand]
    private async Task CreateEmailDraftAsync()
    {
        // The address is not printed on the invoice, so it is checked here rather than before Generate.
        if (InvoiceFieldValidator.ValidateEmail(CustomerEmail) is { } emailProblem)
        {
            SetStatus(emailProblem + " Fix it in the pasted email / customer record, or clear it to pick a recipient in your mail app.", StatusSeverity.Warning);
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(LastGeneratedPath) || !File.Exists(LastGeneratedPath))
            {
                await GenerateWordCoreAsync(false);
                if (string.IsNullOrWhiteSpace(LastGeneratedPath) || !File.Exists(LastGeneratedPath))
                    return;
            }

            IsBusy = true;
            var subject = $"Invoice {System.IO.Path.GetFileNameWithoutExtension(LastGeneratedPath)} — {Make} {Model}".Trim(' ', '—');
            var summary =
                $"Dear {CustomerName},\n\n" +
                $"Please find your vehicle export invoice for {Make} {Model}".Trim() +
                (string.IsNullOrWhiteSpace(ChassisNumber) ? "" : $" (chassis {ChassisCode}-{ChassisNumber})") +
                $".\nTotal: {TotalAmount:N0} {Currency}.\n\nRegards";

            var outcome = _mailDraft.OpenMailDraft(
                CustomerEmail,
                subject,
                summary,
                LastGeneratedPath);

            StatusMessage = outcome.Message;
        }
        catch (Exception ex)
        {
            ReportError("Creating email draft", ex);
        }
        finally { IsBusy = false; }
    }

    public void ApplyDroppedFile(string filePath)
    {
        _ = ApplyDroppedFileAsync(filePath);
    }

    private async Task ApplyDroppedFileAsync(string filePath)
    {
        try
        {
            IsBusy = true;
            var ext = System.IO.Path.GetExtension(filePath).ToLowerInvariant();
            if (ext is ".msg" or ".eml")
            {
                var result = await _emailIngestion.ParseMessageFileAsync(filePath);
                ApplyExtracted(result.Extracted, result.BodyText);
                if (!string.IsNullOrWhiteSpace(result.SenderEmail) && string.IsNullOrWhiteSpace(CustomerEmail))
                    CustomerEmail = result.SenderEmail;
                StatusMessage = $"Dropped file parsed: {System.IO.Path.GetFileName(filePath)}";
            }
            else if (ext is ".xlsx")
            {
                var rows = await _excel.ImportVehiclesAsync(filePath);
                if (rows.Count > 0)
                    ApplyExtracted(rows[0], RawSourceText);
                StatusMessage = $"Dropped Excel imported ({rows.Count} rows).";
            }
        }
        catch (Exception ex)
        {
            ReportError("Reading dropped file", ex);
        }
        finally { IsBusy = false; }
    }

    private void ApplyExtracted(ExtractedVehicleFields f, string? rawText)
    {
        if (!string.IsNullOrWhiteSpace(rawText))
            RawSourceText = rawText;

        if (!string.IsNullOrWhiteSpace(f.StockNumber)) StockNumber = f.StockNumber;
        if (!string.IsNullOrWhiteSpace(f.ChassisCode)) ChassisCode = f.ChassisCode!;
        if (!string.IsNullOrWhiteSpace(f.ChassisNumber)) ChassisNumber = f.ChassisNumber!;
        if (!string.IsNullOrWhiteSpace(f.Make)) Make = f.Make!;
        if (!string.IsNullOrWhiteSpace(f.Model)) Model = f.Model!;
        if (f.Year is > 1900) ManufacturingYear = f.Year.Value;
        if (f.Mileage is > 0) Mileage = f.Mileage.Value;
        if (!string.IsNullOrWhiteSpace(f.Color)) ExteriorColor = f.Color;
        if (f.Price is > 0) PriceAmount = f.Price.Value;
        if (f.EngineCc is > 0) EngineCapacityCc = f.EngineCc;
        if (!string.IsNullOrWhiteSpace(f.EngineNumber)) EngineNumber = f.EngineNumber;
        if (f.Doors is > 0) Doors = f.Doors;
        if (f.Seats is > 0) Seats = f.Seats;
        if (f.UnladenWeightKg is > 0) UnladenWeightKg = f.UnladenWeightKg;
        if (!string.IsNullOrWhiteSpace(f.Condition)) Condition = f.Condition!;
        if (!string.IsNullOrWhiteSpace(f.Steering)) Steering = f.Steering!;
        if (!string.IsNullOrWhiteSpace(f.BodyType)) BodyType = f.BodyType;
        if (!string.IsNullOrWhiteSpace(f.DestinationPort)) DestinationPort = f.DestinationPort;
        if (!string.IsNullOrWhiteSpace(f.DestinationCountry)) DestinationCountry = f.DestinationCountry;
        if (!string.IsNullOrWhiteSpace(f.TradeTerm)) TradeTerm = f.TradeTerm!;
        if (!string.IsNullOrWhiteSpace(f.CustomerName)) CustomerName = f.CustomerName!;
        if (!string.IsNullOrWhiteSpace(f.CustomerAddress)) CustomerAddress = f.CustomerAddress!;
        if (!string.IsNullOrWhiteSpace(f.AuctionGrade)) AuctionGrade = f.AuctionGrade;
        if (!string.IsNullOrWhiteSpace(f.FuelType)) FuelType = f.FuelType!.ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(f.Transmission)) Transmission = f.Transmission!;
        if (!string.IsNullOrWhiteSpace(f.GradeTrim)) GradeTrim = f.GradeTrim;
        HistoryNotes = f.TranslatedRemarks ?? f.JapaneseRemarks ?? HistoryNotes;

        var consigneeMatchesCustomer =
            string.IsNullOrWhiteSpace(f.ConsigneeName)
            || string.Equals(f.ConsigneeName, f.CustomerName, StringComparison.OrdinalIgnoreCase);
        IsConsigneeSameAsCustomer = consigneeMatchesCustomer;
        if (!string.IsNullOrWhiteSpace(f.ConsigneeName))
            ConsigneeName = f.ConsigneeName!;
        else if (IsConsigneeSameAsCustomer)
            ConsigneeName = CustomerName;
        if (!string.IsNullOrWhiteSpace(f.ConsigneeAddress))
            ConsigneeAddress = f.ConsigneeAddress!;
        else if (IsConsigneeSameAsCustomer)
            ConsigneeAddress = CustomerAddress;
    }

    /// <summary>
    /// Stages the customer (upsert), vehicle (upsert) and a new invoice in the change tracker WITHOUT saving.
    /// Run it inside <see cref="IUnitOfWork.AtomicAsync{T}"/> so the three rows are committed together or not at all.
    /// </summary>
    private async Task<(Customer customer, Vehicle vehicle, Invoice invoice)> BuildInvoiceGraphAsync(bool isDraft)
    {
        if (string.IsNullOrWhiteSpace(ChassisNumber))
            throw new InvalidOperationException("Chassis number is required.");
        if (string.IsNullOrWhiteSpace(CustomerName))
            throw new InvalidOperationException("Customer name is required.");

        {
            var normalized = _chassisParser.Normalize(ChassisCode, ChassisNumber);

            var customer = await _uow.Customers.FindByNameOrPhoneAsync(CustomerName)
                           ?? await _uow.Customers.FindByNameOrPhoneAsync(CustomerPhone);
            if (customer is null)
            {
                customer = new Customer
                {
                    FullName = CustomerName,
                    CompanyName = CompanyName,
                    Phone = CustomerPhone,
                    Email = CustomerEmail,
                    Address = CustomerAddress,
                    TaxOrNationalId = TaxOrNationalId
                };
                await _uow.Customers.AddAsync(customer);
            }
            else
            {
                customer.Phone = string.IsNullOrWhiteSpace(CustomerPhone) ? customer.Phone : CustomerPhone;
                customer.Email = string.IsNullOrWhiteSpace(CustomerEmail) ? customer.Email : CustomerEmail;
                customer.Address = string.IsNullOrWhiteSpace(CustomerAddress) ? customer.Address : CustomerAddress;
                customer.CompanyName = CompanyName ?? customer.CompanyName;
                _uow.Customers.Update(customer);
            }

            var vehicle = await _uow.Vehicles.FindByChassisNumberAsync(ChassisNumber);
            var isNewVehicle = vehicle is null;
            vehicle ??= new Vehicle();

            vehicle.StockNumber = StockNumber;
            vehicle.ChassisCode = ChassisCode.ToUpperInvariant();
            vehicle.ChassisNumber = ChassisNumber.Trim();
            vehicle.FullChassisNormalized = normalized;
            vehicle.Make = Make;
            vehicle.Model = Model;
            vehicle.GradeTrim = GradeTrim;
            vehicle.ManufacturingYear = ManufacturingYear;
            vehicle.EngineCapacityCc = EngineCapacityCc;
            vehicle.EngineNumber = EngineNumber;
            vehicle.ExteriorColor = ExteriorColor;
            vehicle.FuelType = FuelType;
            vehicle.Transmission = Transmission;
            vehicle.Mileage = Mileage;
            vehicle.MileageUnit = MileageUnit;
            vehicle.Doors = Doors;
            vehicle.Condition = Condition;
            vehicle.Steering = Steering;
            vehicle.Seats = Seats;
            vehicle.BodyType = BodyType;
            vehicle.UnladenWeightKg = UnladenWeightKg;
            vehicle.AuctionGrade = AuctionGrade;
            vehicle.HistoryNotes = HistoryNotes;
            vehicle.UpdatedAt = DateTime.UtcNow;

            // Values first, then tell the repository (Update may copy onto an already-tracked instance).
            if (isNewVehicle)
                await _uow.Vehicles.AddAsync(vehicle);
            else
                _uow.Vehicles.Update(vehicle);

            if (IsConsigneeSameAsCustomer)
            {
                ConsigneeName = CustomerName;
                ConsigneeAddress = CustomerAddress;
            }

            // Prefer user-entered number only when it is unused; otherwise allocate the next unique number.
            // (Re-generating with a previous InvoiceNumber still filled used to hit UNIQUE and fail save.)
            Currency = AppSettingsService.NormalizeCurrency(Currency);
            EnsureCurrencyInList(Currency);
            var number = await ResolveInvoiceNumberAsync();
            var invoice = new Invoice
            {
                InvoiceNumber = number,
                InvoiceDate = InvoiceDate == default ? DateTime.Today : InvoiceDate,
                // New rows have no Id yet: link through the navigation so EF inserts them first in the same save.
                CustomerId = customer.Id,
                VehicleId = vehicle.Id,
                Customer = customer.Id == 0 ? customer : null,
                Vehicle = vehicle.Id == 0 ? vehicle : null,
                DestinationPort = DestinationPort?.ToUpperInvariant(),
                DestinationCountry = DestinationCountry?.ToUpperInvariant(),
                IsConsigneeSameAsCustomer = IsConsigneeSameAsCustomer,
                ConsigneeName = ConsigneeName,
                ConsigneeAddress = ConsigneeAddress,
                TradeTerm = TradeTerm,
                PriceAmount = PriceAmount,
                SalePrice = PriceAmount,
                TaxAmount = TaxAmount,
                AdditionalFees = AdditionalFees,
                TotalAmount = TotalAmount,
                Currency = Currency,
                PaymentMethod = PaymentMethod,
                Notes = InvoiceNotes,
                // Only set FK — SelectedBankProfile is AsNoTracking; assigning the navigation
                // makes EF try to INSERT a duplicate BankProfiles row (PK violation).
                BankProfileId = SelectedBankProfile?.Id,
                IsDraft = isDraft
            };
            await _uow.Invoices.AddAsync(invoice);
            return (customer, vehicle, invoice);
        }
    }

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { CrashLog.Write("Removing document of a failed invoice save", ex); }
    }

    private async Task<string> ResolveInvoiceNumberAsync()
    {
        var requested = InvoiceNumber?.Trim();
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var existing = await _uow.Invoices.GetByNumberAsync(requested);
            if (existing is null)
                return requested;
        }

        return await _uow.Invoices.GenerateNextInvoiceNumberAsync();
    }

    private static string FormatException(Exception ex)
    {
        // Known situations (file open in Word, duplicate key, locked DB...) get a plain-language sentence.
        var friendly = ErrorText.Describe(ex);
        if (!string.Equals(friendly, ex.Message.Trim(), StringComparison.Ordinal))
            return friendly;

        var parts = new List<string> { ex.Message };
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
            parts.Add(inner.Message);
        return string.Join(" → ", parts.Distinct());
    }

    private static InvoiceGenerationRequest BuildGenerationRequest(
        Invoice invoice,
        Customer customer,
        Vehicle vehicle,
        BankProfile? bank)
        => new()
        {
            InvoiceNumber = invoice.InvoiceNumber,
            InvoiceDate = invoice.InvoiceDate,
            DestinationPort = invoice.DestinationPort,
            DestinationCountry = invoice.DestinationCountry,
            CustomerName = customer.FullName,
            CustomerPhone = customer.Phone,
            CustomerEmail = customer.Email,
            CustomerAddress = customer.Address,
            CompanyName = customer.CompanyName,
            ConsigneeName = invoice.ConsigneeName ?? customer.FullName,
            ConsigneeAddress = invoice.ConsigneeAddress ?? customer.Address,
            StockNumber = vehicle.StockNumber,
            Make = vehicle.Make,
            Model = vehicle.Model,
            GradeTrim = vehicle.GradeTrim,
            Year = vehicle.ManufacturingYear,
            ChassisCode = vehicle.ChassisCode,
            ChassisNumber = vehicle.ChassisNumber,
            EngineCc = vehicle.EngineCapacityCc,
            EngineNumber = vehicle.EngineNumber,
            Color = vehicle.ExteriorColor,
            Mileage = vehicle.Mileage,
            MileageUnit = vehicle.MileageUnit,
            Doors = vehicle.Doors,
            Condition = vehicle.Condition,
            Steering = vehicle.Steering,
            Seats = vehicle.Seats,
            BodyType = vehicle.BodyType,
            FuelType = vehicle.FuelType,
            UnladenWeightKg = vehicle.UnladenWeightKg,
            Transmission = vehicle.Transmission,
            AuctionGrade = vehicle.AuctionGrade,
            HistoryNotes = vehicle.HistoryNotes,
            TradeTerm = invoice.TradeTerm,
            PriceAmount = invoice.PriceAmount > 0 ? invoice.PriceAmount : invoice.SalePrice,
            SalePrice = invoice.SalePrice,
            TaxAmount = invoice.TaxAmount,
            AdditionalFees = invoice.AdditionalFees,
            TotalAmount = invoice.TotalAmount,
            Currency = invoice.Currency,
            PaymentMethod = invoice.PaymentMethod,
            Notes = invoice.Notes,
            BankName = bank?.BankName,
            AccountHolderName = bank?.AccountHolderName,
            AccountNumber = bank?.AccountNumber,
            BranchName = bank?.BranchName,
            BranchCode = bank?.BranchCode,
            BranchAddress = bank?.BranchAddress,
            SwiftCode = bank?.SwiftCode,
            IntermediaryBankName = bank?.IntermediaryBankName,
            IntermediaryCountry = bank?.IntermediaryCountry,
            IntermediaryBranch = bank?.IntermediaryBranch,
            IntermediarySwiftCode = bank?.IntermediarySwiftCode
        };
}
