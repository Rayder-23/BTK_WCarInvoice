namespace CarInvoice.Core.DTOs;

/// <summary>One RapidOCR text box in page pixel coordinates.</summary>
public sealed record EcjOcrBox(string Text, float X0, float Y0, float X1, float Y1, float Score)
{
    public float CenterX => (X0 + X1) / 2f;
    public float CenterY => (Y0 + Y1) / 2f;
    public float Width => X1 - X0;
    public float Height => Y1 - Y0;

    public EcjOcrBox Offset(float dx, float dy, float scale = 1f)
        => this with { X0 = X0 / scale + dx, Y0 = Y0 / scale + dy, X1 = X1 / scale + dx, Y1 = Y1 / scale + dy };
}

/// <summary>Result of single-pass page OCR + label-anchored box assignment.</summary>
public sealed class EcjLayoutResult
{
    /// <summary>Validated source-language field values keyed by <see cref="EcjCertificate"/> property name.</summary>
    public Dictionary<string, string> Fields { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mean OCR box score per field (0–1).</summary>
    public Dictionary<string, float> Confidence { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fields that were found but are uncertain (fallback / derived / ambiguous).</summary>
    public HashSet<string> NeedsReview { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Warnings { get; init; } = new();

    /// <summary>Row-grouped page text (for the raw text box and legacy text parser fallback).</summary>
    public string RawText { get; init; } = string.Empty;

    public IReadOnlyList<EcjOcrBox> Boxes { get; init; } = Array.Empty<EcjOcrBox>();

    /// <summary>Number of printed form labels found and used to fit the canonical layout.</summary>
    public int AnchorsMatched { get; init; }
}
