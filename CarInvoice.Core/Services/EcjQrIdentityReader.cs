using System.Text.RegularExpressions;
using SkiaSharp;
using ZXing;
using ZXing.SkiaSharp;

namespace CarInvoice.Core.Services;

/// <summary>
/// Decodes the bottom-left ASCII QR on a Japanese ECJ scan.
/// Payload form: <c>M03{ArrangementNo}{ChassisNo}</c>.
/// </summary>
public static partial class EcjQrIdentityReader
{
    public sealed record Result(bool Success, string Payload, string ArrangementNo, string ChassisNo, string? Error);

    /// <summary>Decode leftmost QR from a full-page PNG (300 DPI recommended).</summary>
    public static Result TryDecode(byte[] pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0)
            return new Result(false, string.Empty, string.Empty, string.Empty, "Empty image.");

        using var full = SKBitmap.Decode(pngBytes);
        if (full is null)
            return new Result(false, string.Empty, string.Empty, string.Empty, "Could not decode PNG.");

        var reader = CreateReader();

        // Prefer tight left crops first — a wider crop often returns only the middle/right Shift-JIS QRs.
        foreach (var (wFrac, hFrac) in new[]
                 {
                     (0.12f, 0.20f), (0.15f, 0.25f), (0.10f, 0.18f),
                     (0.18f, 0.22f), (0.22f, 0.28f), (0.30f, 0.35f), (0.40f, 0.40f),
                 })
        {
            using var crop = CropBottomLeft(full, wFrac, hFrac);
            var hit = TryDecodeBitmap(reader, crop);
            if (hit.Success) return hit;

            // Upscale hard scans (keep original crop scale as primary).
            using var up = Upscale(crop, 2f);
            hit = TryDecodeBitmap(reader, up);
            if (hit.Success) return hit;
        }

        // Fallback: whole page
        var whole = TryDecodeBitmap(reader, full);
        if (whole.Success) return whole;

        using var upFull = Upscale(full, 1.5f);
        whole = TryDecodeBitmap(reader, upFull);
        if (whole.Success) return whole;

        return new Result(false, string.Empty, string.Empty, string.Empty, "No M03 QR decoded.");
    }

    private static BarcodeReader CreateReader() => new()
    {
        AutoRotate = true,
        Options =
        {
            PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
            TryHarder = true,
            PureBarcode = false,
            CharacterSet = "ISO-8859-1",
        }
    };

    private static Result TryDecodeBitmap(BarcodeReader reader, SKBitmap bmp)
    {
        var hits = reader.DecodeMultiple(bmp) ?? Array.Empty<ZXing.Result>();
        // Prefer payloads that already look like M03 before ordering by geometry.
        foreach (var hit in OrderLeftmost(hits).OrderBy(h => h.Text.StartsWith("M03", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            var parsed = TryParsePayload(hit.Text);
            if (parsed.Success)
                return parsed;
        }

        // Single decode as a last try on this bitmap.
        var one = reader.Decode(bmp);
        if (one is not null)
        {
            var parsed = TryParsePayload(one.Text);
            if (parsed.Success) return parsed;
        }

        return new Result(false, string.Empty, string.Empty, string.Empty, null);
    }

    private static SKBitmap CropBottomLeft(SKBitmap full, float wFrac, float hFrac)
    {
        var cropW = Math.Max(80, (int)(full.Width * wFrac));
        var cropH = Math.Max(80, (int)(full.Height * hFrac));
        var left = 0;
        var top = Math.Max(0, full.Height - cropH);
        var cropped = new SKBitmap(cropW, cropH);
        using var canvas = new SKCanvas(cropped);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(full, SKRect.Create(left, top, cropW, cropH), SKRect.Create(0, 0, cropW, cropH));
        return cropped;
    }

    private static SKBitmap Upscale(SKBitmap src, float scale)
    {
        var w = Math.Max(1, (int)Math.Round(src.Width * scale));
        var h = Math.Max(1, (int)Math.Round(src.Height * scale));
        var dst = new SKBitmap(w, h);
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(SKMatrix.CreateScale(scale, scale));
        canvas.DrawBitmap(src, 0, 0);
        return dst;
    }

    private static IEnumerable<ZXing.Result> OrderLeftmost(IEnumerable<ZXing.Result?> hits)
        => hits
            .Where(h => h is not null && !string.IsNullOrWhiteSpace(h.Text))
            .Select(h => h!)
            .OrderBy(h =>
            {
                var pts = h.ResultPoints;
                if (pts is null || pts.Length == 0) return 0f;
                return pts.Average(p => p.X);
            });

    public static Result TryParsePayload(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new Result(false, string.Empty, string.Empty, string.Empty, "Empty payload.");

        var payload = text.Trim();
        if (!payload.StartsWith("M03", StringComparison.OrdinalIgnoreCase))
            return new Result(false, payload, string.Empty, string.Empty, "Payload is not M03+arrangement+chassis.");

        var body = payload[3..];
        // Chassis is always TYPE-DIGITS at the end; arrangement is everything before it (may include hex).
        var chassisMatch = ChassisTailRegex().Match(body);
        if (!chassisMatch.Success)
            return new Result(false, payload, string.Empty, string.Empty, "Payload is not M03+arrangement+chassis.");

        var chassis = chassisMatch.Groups["chassis"].Value.ToUpperInvariant();
        var arr = body[..^chassis.Length];
        if (arr.Length < 10)
            return new Result(false, payload, string.Empty, string.Empty, "Arrangement number too short.");

        return new Result(true, payload, arr, chassis, null);
    }

    // Require a letter in the model prefix so digits from arrangement are not stolen (e.g. …0921GP5-3211796).
    [GeneratedRegex(@"(?<chassis>[A-Z][A-Z0-9]{1,7}-\d{5,8})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChassisTailRegex();
}
