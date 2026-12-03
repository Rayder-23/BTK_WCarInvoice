using Docnet.Core;
using Docnet.Core.Models;
using SkiaSharp;
using UglyToad.PdfPig;

namespace CarInvoice.Core.Services;

/// <summary>
/// ECJ PDF helpers: PdfPig for text-layer detection; Docnet/PDFium for 300 DPI page renders.
/// </summary>
public static class EcjPdfImageExtractor
{
    public const int DefaultDpi = 300;

    /// <summary>Extracts raw text when the PDF has a text layer (English / digital samples).</summary>
    public static string ExtractText(string pdfPath)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException("ECJ PDF not found.", pdfPath);

        using var doc = PdfDocument.Open(pdfPath);
        var parts = new List<string>();
        foreach (var page in doc.GetPages())
        {
            var t = page.Text;
            if (!string.IsNullOrWhiteSpace(t))
                parts.Add(t);
        }
        return string.Join("\n", parts);
    }

    /// <summary>Renders every page to PNG at the given DPI via PDFium (Docnet).</summary>
    public static IReadOnlyList<DTOs.EcjRenderedPage> RenderPagesAtDpi(string pdfPath, int dpi = DefaultDpi)
    {
        if (!File.Exists(pdfPath))
            throw new FileNotFoundException("ECJ PDF not found.", pdfPath);

        var scale = dpi / 72.0;
        var pages = new List<DTOs.EcjRenderedPage>();

        using var docReader = DocLib.Instance.GetDocReader(pdfPath, new PageDimensions(scale));
        for (var i = 0; i < docReader.GetPageCount(); i++)
        {
            using var pageReader = docReader.GetPageReader(i);
            var width = pageReader.GetPageWidth();
            var height = pageReader.GetPageHeight();
            var bgra = pageReader.GetImage();
            var png = BgraToPng(bgra, width, height);
            pages.Add(new DTOs.EcjRenderedPage
            {
                PageIndex = i,
                Width = width,
                Height = height,
                PngBytes = png,
            });
        }

        return pages;
    }

    /// <summary>Legacy alias — returns PNG bytes from PDFium renders (not raw embedded JPEG streams).</summary>
    public static IReadOnlyList<byte[]> ExtractPageImages(string pdfPath)
        => RenderPagesAtDpi(pdfPath).Select(p => p.PngBytes).ToList();

    private static byte[] BgraToPng(byte[] bgra, int width, int height)
    {
        // Docnet returns BGRA with stride = width * 4.
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        var dest = bitmap.GetPixels();
        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, dest, Math.Min(bgra.Length, width * height * 4));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 95);
        return data.ToArray();
    }
}
