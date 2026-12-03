using CarInvoice.Core.Services;
using SkiaSharp;
using Xunit;
using ZXing;
using ZXing.QrCode;
using ZXing.SkiaSharp.Rendering;

namespace CarInvoice.Core.Tests;

public class EcjQrIdentityReaderTests
{
    [Fact]
    public void TryDecode_FindsLeftmostM03OnSyntheticPage()
    {
        var payload = "M033522025023090921GP5-3211796";
        var png = CreatePageWithBottomLeftQr(payload, width: 1200, height: 850);
        var result = EcjQrIdentityReader.TryDecode(png);
        Assert.True(result.Success, result.Error);
        Assert.Equal("3522025023090921", result.ArrangementNo);
        Assert.Equal("GP5-3211796", result.ChassisNo);
        Assert.Equal(payload, result.Payload);
    }

    private static byte[] CreatePageWithBottomLeftQr(string payload, int width, int height)
    {
        using var bmp = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.White);
            // Title-ish bar so the page isn't blank.
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            canvas.DrawRect(40, 30, width - 80, 18, paint);

            var writer = new BarcodeWriter<SKBitmap>
            {
                Format = BarcodeFormat.QR_CODE,
                Options = new QrCodeEncodingOptions
                {
                    Height = 180,
                    Width = 180,
                    Margin = 1,
                    CharacterSet = "ISO-8859-1",
                },
                Renderer = new SKBitmapRenderer()
            };
            using var qr = writer.Write(payload);
            var left = 20;
            var top = height - qr.Height - 20;
            canvas.DrawBitmap(qr, left, top);
        }

        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
