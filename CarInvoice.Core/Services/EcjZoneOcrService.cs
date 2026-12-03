using System.Runtime.InteropServices;
using CarInvoice.Core.DTOs;
using CarInvoice.Core.Interfaces;
using RapidOcrNet;
using SkiaSharp;

namespace CarInvoice.Core.Services;

/// <summary>
/// Offline RapidOCR (PP-OCRv4 Japanese) for ECJ scans.
/// One high-resolution full-page detection keeps every text box with its rectangle and score;
/// <see cref="EcjBoxLayoutExtractor"/> then assigns boxes to fields via the printed form labels and
/// re-reads only cells that fail validation from small upscaled / binarized crops.
/// </summary>
public sealed class EcjZoneOcrService : IEcjOcrService, IDisposable
{
    /// <summary>Full-page options: keep the 300 DPI page at native size so boxes stay per-cell.</summary>
    public static readonly RapidOcrOptions PageOptions = RapidOcrOptions.Default with
    {
        MaxSideLen = 3600,
        LimitSideLen = 3508,
        ImgResize = 3508,
    };

    private readonly string _modelsPath;
    private readonly object _lock = new();
    private RapidOcr? _engine;
    private bool _probed;
    private bool _available;
    private string _unavailable = "RapidOCR Japanese models are not available.";

    public EcjZoneOcrService(string? modelsPath = null)
    {
        _modelsPath = modelsPath ?? ResolveDefaultModelsPath();
    }

    public bool IsJapaneseAvailable
    {
        get
        {
            EnsureProbed();
            return _available;
        }
    }

    public string UnavailableMessage => _unavailable;

    /// <summary>Row-grouped page text from the single full-page pass.</summary>
    public Task<string> RecognizeAsync(byte[] imageBytes, CancellationToken ct = default)
        => Task.Run(() =>
        {
            using var bmp = Decode(imageBytes);
            return bmp is null ? string.Empty : EcjBoxLayoutExtractor.BuildRawText(DetectPage(bmp, ct));
        }, ct);

    /// <summary>Single-pass page OCR + label-anchored field assignment with validated values.</summary>
    public Task<EcjLayoutResult> RecognizeLayoutAsync(byte[] pagePng, CancellationToken ct = default)
        => Task.Run(() =>
        {
            using var bmp = Decode(pagePng) ?? throw new InvalidOperationException("Could not decode the rendered page image.");
            var boxes = DetectPage(bmp, ct);
            return EcjBoxLayoutExtractor.Extract(boxes, bmp.Width, bmp.Height,
                (x0, y0, x1, y1, variant) =>
                {
                    ct.ThrowIfCancellationRequested();
                    return ReadRegion(bmp, x0, y0, x1, y1, variant);
                });
        }, ct);

    /// <summary>All text boxes on the page (page pixel coordinates).</summary>
    public IReadOnlyList<EcjOcrBox> DetectPage(SKBitmap page, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsJapaneseAvailable) throw new InvalidOperationException(UnavailableMessage);
        lock (_lock)
        {
            var engine = _engine ?? throw new InvalidOperationException(UnavailableMessage);
            var result = engine.Detect(page, PageOptions, ct);
            return ToBoxes(result, 0, 0, 1f);
        }
    }

    /// <summary>
    /// Re-reads one page region. Variants: 0 = 1×, 1 = 2×, 2 = 1× binarized, 3 = 2× binarized,
    /// 4 = 3×, 5 = 3× binarized (binarizing removes the halftone/"COPY" background that hides wide-spaced Latin text).
    /// </summary>
    public IReadOnlyList<EcjOcrBox> ReadRegion(SKBitmap page, float x0, float y0, float x1, float y1, int variant)
    {
        var scale = variant switch { 1 or 3 => 2f, 4 or 5 => 3f, _ => 1f };
        var binarize = variant is 2 or 3 or 5;
        var rx0 = (int)Math.Clamp(Math.Floor(x0), 0, page.Width - 1);
        var ry0 = (int)Math.Clamp(Math.Floor(y0), 0, page.Height - 1);
        var rx1 = (int)Math.Clamp(Math.Ceiling(x1), rx0 + 1, page.Width);
        var ry1 = (int)Math.Clamp(Math.Ceiling(y1), ry0 + 1, page.Height);
        const int pad = 24;
        var w = (int)((rx1 - rx0 + 2 * pad) * scale);
        var h = (int)((ry1 - ry0 + 2 * pad) * scale);

        using var crop = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(crop))
        using (var image = SKImage.FromBitmap(page))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawImage(image,
                SKRect.Create(rx0, ry0, rx1 - rx0, ry1 - ry0),
                SKRect.Create(pad * scale, pad * scale, (rx1 - rx0) * scale, (ry1 - ry0) * scale),
                new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
        if (binarize) Binarize(crop, 120);

        lock (_lock)
        {
            var engine = _engine ?? throw new InvalidOperationException(UnavailableMessage);
            var result = engine.Detect(crop, RapidOcrOptions.Default);
            return ToBoxes(result, rx0 - pad, ry0 - pad, scale);
        }
    }

    private static IReadOnlyList<EcjOcrBox> ToBoxes(OcrResult? result, float dx, float dy, float scale)
    {
        if (result?.TextBlocks is null || result.TextBlocks.Length == 0)
            return Array.Empty<EcjOcrBox>();
        var list = new List<EcjOcrBox>(result.TextBlocks.Length);
        foreach (var b in result.TextBlocks)
        {
            if (string.IsNullOrWhiteSpace(b.Text) || b.BoxPoints is not { Length: > 0 }) continue;
            var box = new EcjOcrBox(b.Text.Trim(),
                b.BoxPoints.Min(p => p.X), b.BoxPoints.Min(p => p.Y),
                b.BoxPoints.Max(p => p.X), b.BoxPoints.Max(p => p.Y),
                b.BoxScore);
            list.Add(box.Offset(dx, dy, scale));
        }
        return list;
    }

    private static void Binarize(SKBitmap bmp, int threshold)
    {
        var bytes = bmp.Bytes; // BGRA copy
        for (var i = 0; i + 3 < bytes.Length; i += 4)
        {
            var lum = (bytes[i + 2] * 30 + bytes[i + 1] * 59 + bytes[i] * 11) / 100;
            var v = (byte)(lum < threshold ? 0 : 255);
            bytes[i] = v;
            bytes[i + 1] = v;
            bytes[i + 2] = v;
            bytes[i + 3] = 255;
        }
        Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
    }

    private static SKBitmap? Decode(byte[] bytes)
        => bytes is null || bytes.Length == 0 ? null : SKBitmap.Decode(bytes);

    private void EnsureProbed()
    {
        if (_probed) return;
        lock (_lock)
        {
            if (_probed) return;
            _probed = true;
            try
            {
                var det = Path.Combine(_modelsPath, "ch_PP-OCRv4_det_mobile.onnx");
                var cls = Path.Combine(_modelsPath, "ch_ppocr_mobile_v2.0_cls_mobile.onnx");
                var rec = Path.Combine(_modelsPath, "japan_PP-OCRv4_rec_mobile.onnx");
                var keys = Path.Combine(_modelsPath, "japan_dict.txt");
                if (!File.Exists(det) || !File.Exists(cls) || !File.Exists(rec) || !File.Exists(keys))
                {
                    _available = false;
                    _unavailable = $"RapidOCR Japanese models were not found under '{_modelsPath}'.";
                    return;
                }

                var engine = new RapidOcr();
                engine.InitModels(det, cls, rec, keys, 0);
                _engine = engine;
                _available = true;
            }
            catch (Exception ex)
            {
                _available = false;
                _unavailable = $"RapidOCR failed to initialize: {ex.Message}";
                _engine?.Dispose();
                _engine = null;
            }
        }
    }

    private static string ResolveDefaultModelsPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "OcrModels"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarInvoice", "OcrModels"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CarInvoice.Desktop", "OcrModels")),
        };
        foreach (var c in candidates)
        {
            if (File.Exists(Path.Combine(c, "japan_PP-OCRv4_rec_mobile.onnx")))
                return c;
        }
        return candidates[0];
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _engine?.Dispose();
            _engine = null;
        }
    }
}
