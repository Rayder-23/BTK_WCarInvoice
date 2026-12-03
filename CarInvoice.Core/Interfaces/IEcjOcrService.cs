namespace CarInvoice.Core.Interfaces;

/// <summary>Offline OCR for scanned Export Certificate page images.</summary>
public interface IEcjOcrService
{
    /// <summary>True when bundled RapidOCR Japanese ONNX models are available.</summary>
    bool IsJapaneseAvailable { get; }

    /// <summary>User-facing message when OCR data is missing.</summary>
    string UnavailableMessage { get; }

    /// <summary>Recognize text from a single page image (JPEG/PNG/BMP bytes).</summary>
    Task<string> RecognizeAsync(byte[] imageBytes, CancellationToken ct = default);
}
