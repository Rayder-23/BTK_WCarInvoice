namespace CarInvoice.Core.DTOs;

/// <summary>
/// English Export Certificate (ECJ) fields matching the MiniWord template
/// derived from Samples/ECJ/ZRR80-03223377-ENGLISH.docx / GP7-091089-English.pdf.
/// </summary>
public sealed class EcjCertificate
{
    public string CertificateNo { get; set; } = string.Empty;
    public string ArrangementNo { get; set; } = string.Empty;

    public string RegistrationNo { get; set; } = string.Empty;
    public string DateOfRegistration { get; set; } = string.Empty;
    public string FirstRegDate { get; set; } = string.Empty;
    public string ChassisNo { get; set; } = string.Empty;

    public string MakerTrademark { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string EngineModel { get; set; } = string.Empty;

    public string NameOfUser { get; set; } = string.Empty;
    public string AddressOfUser { get; set; } = string.Empty;
    public string NameOfOwner { get; set; } = string.Empty;
    public string AddressOfOwner { get; set; } = string.Empty;
    public string LocalityOfPrincipalAbode { get; set; } = string.Empty;

    public string ClassificationOfVehicle { get; set; } = string.Empty;
    public string Use { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string TypeOfBody { get; set; } = string.Empty;
    public string FixedNumber { get; set; } = string.Empty;
    public string MaximCarry { get; set; } = string.Empty;
    public string Weight { get; set; } = string.Empty;
    public string GrossWeight { get; set; } = string.Empty;

    public string EngineCapacity { get; set; } = string.Empty;
    public string ClassificationOfFuel { get; set; } = string.Empty;
    public string SpecificationNo { get; set; } = string.Empty;
    public string ClassificationNo { get; set; } = string.Empty;
    public string Length { get; set; } = string.Empty;
    public string Width { get; set; } = string.Empty;
    public string Height { get; set; } = string.Empty;
    public string FfWeight { get; set; } = string.Empty;
    public string FrWeight { get; set; } = string.Empty;
    public string RfWeight { get; set; } = string.Empty;
    public string RrWeight { get; set; } = string.Empty;

    public string ExportScheduledDay { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string IssueDate { get; set; } = string.Empty;
    public string AuthorityLine { get; set; } = string.Empty;

    /// <summary>Transport branch director / office line for the footer (e.g. Toyama Transport Branch).</summary>
    public string TransportBranchDirector { get; set; } = string.Empty;

    /// <summary>Raw OCR / source text retained for the JP→EN expander.</summary>
    public string RawSourceText { get; set; } = string.Empty;

    /// <summary>Left-QR ASCII payload when decoded (M03…).</summary>
    public string QrPayload { get; set; } = string.Empty;

    public bool QrDecoded { get; set; }

    /// <summary>Rendered first-page PNG for the review UI preview.</summary>
    public byte[]? PreviewImagePng { get; set; }

    /// <summary>Field keys that need human review (names, QR mismatch, low confidence).</summary>
    public HashSet<string> NeedsReviewFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Human-readable review warnings shown in the status banner.</summary>
    public List<string> ReviewWarnings { get; set; } = new();

    /// <summary>Per-field OCR confidence 0–1 when available.</summary>
    public Dictionary<string, float> FieldConfidence { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool FieldNeedsReview(string fieldName)
        => NeedsReviewFields.Contains(fieldName);
}
