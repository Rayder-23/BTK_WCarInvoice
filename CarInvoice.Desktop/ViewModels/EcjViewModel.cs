using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using CarInvoice.Desktop.Services;
using Microsoft.Win32;

namespace CarInvoice.Desktop.ViewModels;

public partial class EcjViewModel : ViewModelBase
{
    private readonly IEcjCertificateService _ecj;
    private readonly IEcjCertificateGeneratorService _word;
    private readonly IEcjOcrService _ocr;
    private readonly IAppSettingsService _settings;
    private readonly IJapaneseTranslationService _glossary;
    private HashSet<string> _needsReview = new(StringComparer.OrdinalIgnoreCase);
    private string _jpNameOfOwner = string.Empty;
    private string _jpNameOfUser = string.Empty;
    private string _jpAddressOfOwner = string.Empty;
    private string _jpAddressOfUser = string.Empty;
    private string _jpLocality = string.Empty;

    [ObservableProperty] private string _sourcePdfPath = string.Empty;
    [ObservableProperty] private string _rawSourceText = string.Empty;
    [ObservableProperty] private string? _generatedDocPath;
    [ObservableProperty] private bool _ocrReady;
    [ObservableProperty] private BitmapImage? _previewImage;
    [ObservableProperty] private bool _hasPreview;
    [ObservableProperty] private bool _hasReviewWarnings;
    [ObservableProperty] private string _reviewBannerText = string.Empty;
    [ObservableProperty] private double _previewZoom = 1.0;
    [ObservableProperty] private string _qrPayloadDisplay = string.Empty;
    [ObservableProperty] private bool _qrDecoded;

    /// <summary>Windows path — bind with PathTextStyle / PathToolTipStyle (not BannerTextStyle).</summary>
    public string? GeneratedDocPathDisplay =>
        string.IsNullOrWhiteSpace(GeneratedDocPath)
            ? null
            : Path.GetFullPath(GeneratedDocPath);

    [ObservableProperty] private string _certificateNo = string.Empty;
    [ObservableProperty] private string _arrangementNo = string.Empty;
    [ObservableProperty] private string _registrationNo = string.Empty;
    [ObservableProperty] private string _dateOfRegistration = string.Empty;
    [ObservableProperty] private string _firstRegDate = string.Empty;
    [ObservableProperty] private string _chassisNo = string.Empty;
    [ObservableProperty] private string _makerTrademark = string.Empty;
    [ObservableProperty] private string _model = string.Empty;
    [ObservableProperty] private string _engineModel = string.Empty;
    [ObservableProperty] private string _nameOfUser = string.Empty;
    [ObservableProperty] private string _addressOfUser = string.Empty;
    [ObservableProperty] private string _nameOfOwner = string.Empty;
    [ObservableProperty] private string _addressOfOwner = string.Empty;
    [ObservableProperty] private string _localityOfPrincipalAbode = string.Empty;
    [ObservableProperty] private string _classificationOfVehicle = string.Empty;
    [ObservableProperty] private string _use = string.Empty;
    [ObservableProperty] private string _purpose = string.Empty;
    [ObservableProperty] private string _typeOfBody = string.Empty;
    [ObservableProperty] private string _fixedNumber = string.Empty;
    [ObservableProperty] private string _maximCarry = string.Empty;
    [ObservableProperty] private string _weight = string.Empty;
    [ObservableProperty] private string _grossWeight = string.Empty;
    [ObservableProperty] private string _engineCapacity = string.Empty;
    [ObservableProperty] private string _classificationOfFuel = string.Empty;
    [ObservableProperty] private string _specificationNo = string.Empty;
    [ObservableProperty] private string _classificationNo = string.Empty;
    [ObservableProperty] private string _length = string.Empty;
    [ObservableProperty] private string _width = string.Empty;
    [ObservableProperty] private string _height = string.Empty;
    [ObservableProperty] private string _ffWeight = string.Empty;
    [ObservableProperty] private string _frWeight = string.Empty;
    [ObservableProperty] private string _rfWeight = string.Empty;
    [ObservableProperty] private string _rrWeight = string.Empty;
    [ObservableProperty] private string _exportScheduledDay = string.Empty;
    [ObservableProperty] private string _note = string.Empty;
    [ObservableProperty] private string _issueDate = string.Empty;
    [ObservableProperty] private string _authorityLine = string.Empty;
    [ObservableProperty] private string _transportBranchDirector = string.Empty;

    [ObservableProperty] private bool _reviewCertificateNo;
    [ObservableProperty] private bool _reviewArrangementNo;
    [ObservableProperty] private bool _reviewRegistrationNo;
    [ObservableProperty] private bool _reviewChassisNo;
    [ObservableProperty] private bool _reviewNameOfOwner;
    [ObservableProperty] private bool _reviewAddressOfOwner;
    [ObservableProperty] private bool _reviewNameOfUser;
    [ObservableProperty] private bool _reviewAddressOfUser;
    [ObservableProperty] private bool _reviewLocality;

    public ObservableCollection<string> ReviewWarnings { get; } = new();

    public bool ShowGenerationActions =>
        StatusSeverity == StatusSeverity.Success && !string.IsNullOrWhiteSpace(GeneratedDocPath);

    public EcjViewModel(
        IEcjCertificateService ecj,
        IEcjCertificateGeneratorService word,
        IEcjOcrService ocr,
        IAppSettingsService settings,
        IJapaneseTranslationService glossary)
    {
        _ecj = ecj;
        _word = word;
        _ocr = ocr;
        _settings = settings;
        _glossary = glossary;
    }

    public Task RefreshAsync() => RunSafeAsync("Refreshing ECJ page", async () =>
    {
        await _settings.LoadAsync();
        OcrReady = _ocr.IsJapaneseAvailable;
        if (!OcrReady)
            SetStatus(_ocr.UnavailableMessage, StatusSeverity.Warning);
        else if (string.IsNullOrWhiteSpace(StatusMessage) || StatusSeverity == StatusSeverity.Warning)
            SetStatus("RapidOCR ready. Open or drop a Ship ECJ PDF to parse.", StatusSeverity.Success);
    });

    [RelayCommand]
    private async Task BrowsePdfAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Japanese Export Certificate PDF",
            Filter = "PDF (*.pdf)|*.pdf",
            CheckFileExists = true
        };
        if (!FileDialogs.Show(dlg, FileDialogs.EcjPdf))
            return;

        await RunSafeAsync("Opening PDF", () => LoadPdfAsync(dlg.FileName));
    }

    public async Task LoadPdfAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetStatus("PDF not found.", StatusSeverity.Error);
            return;
        }

        IsBusy = true;
        GeneratedDocPath = null;
        OnPropertyChanged(nameof(ShowGenerationActions));
        var ct = BeginCancellableOperation();
        try
        {
            SourcePdfPath = Path.GetFullPath(path);
            SetStatus("Rendering PDF and reading certificate…", StatusSeverity.Neutral);
            // PDF render + QR decode + OCR are CPU-bound: keep them off the UI thread so the window stays responsive.
            var pdfPath = SourcePdfPath;
            // WaitAsync: Cancel frees the page immediately even if the OCR engine is mid-recognition;
            // its late result is simply discarded.
            var cert = await Task.Run(() => _ecj.ProcessPdfAsync(pdfPath, ct), ct).WaitAsync(ct);
            ApplyCertificate(cert);
            var severity = cert.NeedsReviewFields.Count > 0 || cert.ReviewWarnings.Count > 0
                ? StatusSeverity.Warning
                : StatusSeverity.Success;
            SetStatus(
                severity == StatusSeverity.Warning
                    ? $"Parsed {Path.GetFileName(SourcePdfPath)}. Review highlighted fields, then generate Word."
                    : $"Parsed {Path.GetFileName(SourcePdfPath)}. Review fields, then generate Word.",
                severity);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            SetStatus("Reading the PDF was cancelled. The previous form values were kept.", StatusSeverity.Warning);
        }
        catch (Exception ex)
        {
            ReportError("Reading certificate PDF", ex);
        }
        finally
        {
            EndCancellableOperation();
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ReparseRawAsync()
    {
        if (string.IsNullOrWhiteSpace(RawSourceText))
        {
            SetStatus("Paste or OCR source text first.", StatusSeverity.Warning);
            return;
        }

        IsBusy = true;
        try
        {
            var cert = await _ecj.ProcessOcrTextAsync(RawSourceText);
            ApplyCertificate(cert);
            SetStatus("Re-parsed from raw source text.", StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            ReportError("Re-parse", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ClearForm()
    {
        ApplyCertificate(new EcjCertificate());
        SourcePdfPath = string.Empty;
        GeneratedDocPath = null;
        PreviewImage = null;
        HasPreview = false;
        OnPropertyChanged(nameof(ShowGenerationActions));
        OnPropertyChanged(nameof(GeneratedDocPathDisplay));
        SetStatus("Cleared.", StatusSeverity.Neutral);
    }

    [RelayCommand]
    private void ZoomIn() => PreviewZoom = Math.Min(3.0, PreviewZoom + 0.25);

    [RelayCommand]
    private void ZoomOut() => PreviewZoom = Math.Max(0.5, PreviewZoom - 0.25);

    [RelayCommand]
    private void ZoomReset() => PreviewZoom = 1.0;

    [RelayCommand]
    private async Task SaveOwnerGlossaryAsync() =>
        await SaveGlossaryAsync(_jpNameOfOwner, NameOfOwner, "EcjOwner", "Owner name");

    [RelayCommand]
    private async Task SaveUserGlossaryAsync() =>
        await SaveGlossaryAsync(_jpNameOfUser, NameOfUser, "EcjOwner", "User name");

    [RelayCommand]
    private async Task SaveOwnerAddressGlossaryAsync() =>
        await SaveGlossaryAsync(_jpAddressOfOwner, AddressOfOwner, "EcjAddress", "Owner address");

    [RelayCommand]
    private async Task SaveUserAddressGlossaryAsync() =>
        await SaveGlossaryAsync(_jpAddressOfUser, AddressOfUser, "EcjAddress", "User address");

    [RelayCommand]
    private async Task SaveLocalityGlossaryAsync() =>
        await SaveGlossaryAsync(_jpLocality, LocalityOfPrincipalAbode, "EcjAddress", "Locality");

    private async Task SaveGlossaryAsync(string japanese, string english, string category, string label)
    {
        if (string.IsNullOrWhiteSpace(japanese) || string.IsNullOrWhiteSpace(english))
        {
            SetStatus($"Cannot save {label}: need both Japanese source and English text.", StatusSeverity.Warning);
            return;
        }

        try
        {
            await _glossary.AddOrUpdateTermAsync(japanese.Trim(), english.Trim(), category);
            SetStatus($"Saved {label} to glossary ({category}).", StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            ReportError("Saving glossary term", ex);
        }
    }

    [RelayCommand]
    private async Task GenerateWordAsync() => await GenerateCoreAsync(openAfter: false);

    [RelayCommand]
    private async Task GenerateAndOpenAsync() => await GenerateCoreAsync(openAfter: true);

    private async Task GenerateCoreAsync(bool openAfter)
    {
        if (string.IsNullOrWhiteSpace(ChassisNo) && string.IsNullOrWhiteSpace(CertificateNo))
        {
            SetStatus("Chassis No or Certificate No is required before generating.", StatusSeverity.Warning);
            return;
        }

        IsBusy = true;
        try
        {
            await _settings.LoadAsync();
            var templateDir = Path.GetDirectoryName(_settings.EcjTemplatePath) ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice", "Templates");
            var template = _word.EnsureDefaultTemplate(templateDir);
            if (string.IsNullOrWhiteSpace(_settings.EcjTemplatePath) || !File.Exists(_settings.EcjTemplatePath))
            {
                _settings.EcjTemplatePath = template;
                await _settings.SaveAsync();
            }

            Directory.CreateDirectory(_settings.EcjOutputFolder);
            var cert = CaptureCertificate();
            var path = await _word.GenerateAsync(cert, _settings.EcjTemplatePath, _settings.EcjOutputFolder, openAfter);
            GeneratedDocPath = path;
            OnPropertyChanged(nameof(ShowGenerationActions));
            OnPropertyChanged(nameof(GeneratedDocPathDisplay));
            SetStatus("English export certificate generated.", StatusSeverity.Success);
        }
        catch (Exception ex)
        {
            ReportError("Generating certificate", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenGeneratedFolder()
    {
        if (string.IsNullOrWhiteSpace(GeneratedDocPath) || !File.Exists(GeneratedDocPath))
            return;
        RunSafe("Opening folder", () => Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{GeneratedDocPath}\"",
            UseShellExecute = true
        }));
    }

    [RelayCommand]
    private void OpenGeneratedDoc()
    {
        if (string.IsNullOrWhiteSpace(GeneratedDocPath) || !File.Exists(GeneratedDocPath))
            return;
        RunSafe("Opening certificate", () => Process.Start(new ProcessStartInfo
        {
            FileName = GeneratedDocPath,
            UseShellExecute = true
        }));
    }

    private void ApplyCertificate(EcjCertificate c)
    {
        CertificateNo = c.CertificateNo;
        ArrangementNo = c.ArrangementNo;
        RegistrationNo = c.RegistrationNo;
        DateOfRegistration = c.DateOfRegistration;
        FirstRegDate = c.FirstRegDate;
        ChassisNo = c.ChassisNo;
        MakerTrademark = c.MakerTrademark;
        Model = c.Model;
        EngineModel = c.EngineModel;
        NameOfUser = c.NameOfUser;
        AddressOfUser = c.AddressOfUser;
        NameOfOwner = c.NameOfOwner;
        AddressOfOwner = c.AddressOfOwner;
        LocalityOfPrincipalAbode = c.LocalityOfPrincipalAbode;
        ClassificationOfVehicle = c.ClassificationOfVehicle;
        Use = c.Use;
        Purpose = c.Purpose;
        TypeOfBody = c.TypeOfBody;
        FixedNumber = c.FixedNumber;
        MaximCarry = c.MaximCarry;
        Weight = c.Weight;
        GrossWeight = c.GrossWeight;
        EngineCapacity = c.EngineCapacity;
        ClassificationOfFuel = c.ClassificationOfFuel;
        SpecificationNo = c.SpecificationNo;
        ClassificationNo = c.ClassificationNo;
        Length = c.Length;
        Width = c.Width;
        Height = c.Height;
        FfWeight = c.FfWeight;
        FrWeight = c.FrWeight;
        RfWeight = c.RfWeight;
        RrWeight = c.RrWeight;
        ExportScheduledDay = c.ExportScheduledDay;
        Note = c.Note;
        IssueDate = c.IssueDate;
        AuthorityLine = c.AuthorityLine;
        TransportBranchDirector = c.TransportBranchDirector;
        RawSourceText = c.RawSourceText;
        QrDecoded = c.QrDecoded;
        QrPayloadDisplay = c.QrDecoded ? c.QrPayload : string.Empty;

        _needsReview = new HashSet<string>(c.NeedsReviewFields, StringComparer.OrdinalIgnoreCase);
        ReviewCertificateNo = Needs("CertificateNo");
        ReviewArrangementNo = Needs("ArrangementNo");
        ReviewRegistrationNo = Needs("RegistrationNo");
        ReviewChassisNo = Needs("ChassisNo");
        ReviewNameOfOwner = Needs("NameOfOwner");
        ReviewAddressOfOwner = Needs("AddressOfOwner");
        ReviewNameOfUser = Needs("NameOfUser");
        ReviewAddressOfUser = Needs("AddressOfUser");
        ReviewLocality = Needs("LocalityOfPrincipalAbode");

        ReviewWarnings.Clear();
        foreach (var w in c.ReviewWarnings)
            ReviewWarnings.Add(w);
        HasReviewWarnings = ReviewWarnings.Count > 0 || _needsReview.Count > 0;
        ReviewBannerText = ReviewWarnings.Count > 0
            ? string.Join(" · ", ReviewWarnings)
            : (_needsReview.Count > 0 ? "Some fields need review (highlighted)." : string.Empty);

        // Retain JP snippets from raw text for glossary save when possible.
        CaptureJapaneseSnippets(c.RawSourceText);

        SetPreview(c.PreviewImagePng);
    }

    private bool Needs(string field) => _needsReview.Contains(field);

    private void CaptureJapaneseSnippets(string raw)
    {
        _jpNameOfOwner = ExtractAfter(raw, "所有者の氏名又は名称", "所有者の住所");
        _jpAddressOfOwner = ExtractAfter(raw, "所有者の住所", "使用者の氏名又は名称");
        _jpNameOfUser = ExtractAfter(raw, "使用者の氏名又は名称", "使用者の住所");
        _jpAddressOfUser = ExtractAfter(raw, "使用者の住所", "使用の本拠の位置");
        _jpLocality = ExtractAfter(raw, "使用の本拠の位置", "自動車の種別");
    }

    private static string ExtractAfter(string raw, string startLabel, string endLabel)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var i = raw.IndexOf(startLabel, StringComparison.Ordinal);
        if (i < 0) return string.Empty;
        i += startLabel.Length;
        var j = raw.IndexOf(endLabel, i, StringComparison.Ordinal);
        var slice = j > i ? raw[i..j] : raw[i..];
        slice = slice.Trim().Trim(':', '：', ' ', '\t', '\r', '\n');
        return slice.Length > 120 ? slice[..120] : slice;
    }

    private void SetPreview(byte[]? png)
    {
        if (png is null || png.Length == 0)
        {
            PreviewImage = null;
            HasPreview = false;
            return;
        }

        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(png);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            PreviewImage = bmp;
            HasPreview = true;
            PreviewZoom = 1.0;
        }
        catch
        {
            PreviewImage = null;
            HasPreview = false;
        }
    }

    private EcjCertificate CaptureCertificate() => new()
    {
        CertificateNo = CertificateNo,
        ArrangementNo = ArrangementNo,
        RegistrationNo = RegistrationNo,
        DateOfRegistration = DateOfRegistration,
        FirstRegDate = FirstRegDate,
        ChassisNo = ChassisNo,
        MakerTrademark = MakerTrademark,
        Model = Model,
        EngineModel = EngineModel,
        NameOfUser = NameOfUser,
        AddressOfUser = AddressOfUser,
        NameOfOwner = NameOfOwner,
        AddressOfOwner = AddressOfOwner,
        LocalityOfPrincipalAbode = LocalityOfPrincipalAbode,
        ClassificationOfVehicle = ClassificationOfVehicle,
        Use = Use,
        Purpose = Purpose,
        TypeOfBody = TypeOfBody,
        FixedNumber = FixedNumber,
        MaximCarry = MaximCarry,
        Weight = Weight,
        GrossWeight = GrossWeight,
        EngineCapacity = EngineCapacity,
        ClassificationOfFuel = ClassificationOfFuel,
        SpecificationNo = SpecificationNo,
        ClassificationNo = ClassificationNo,
        Length = Length,
        Width = Width,
        Height = Height,
        FfWeight = FfWeight,
        FrWeight = FrWeight,
        RfWeight = RfWeight,
        RrWeight = RrWeight,
        ExportScheduledDay = ExportScheduledDay,
        Note = Note,
        IssueDate = IssueDate,
        AuthorityLine = AuthorityLine,
        TransportBranchDirector = TransportBranchDirector,
        RawSourceText = RawSourceText,
        QrPayload = QrPayloadDisplay,
        QrDecoded = QrDecoded,
    };
}
