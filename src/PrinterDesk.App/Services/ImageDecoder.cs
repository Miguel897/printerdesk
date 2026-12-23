using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PrinterDesk.Core.Pdfium;

namespace PrinterDesk.App.Services;

/// <summary>Decodes images PDFium cannot read (PNG) for <see cref="Core.Documents.PdfExporter"/>.</summary>
public static class ImageDecoder
{
    /// <summary>Full-size BGRA pixels with any transparency blended onto white (alpha is then 255).</summary>
    public static RenderedBitmap DecodeOnWhite(string path)
    {
        BitmapSource frame;
        using (var stream = File.OpenRead(path))
            frame = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];

        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);

        for (var i = 0; i < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (a == 255)
                continue;
            // Composite over white: c' = c·a + 255·(1 − a).
            var white = 255 * (255 - a);
            pixels[i] = (byte)((pixels[i] * a + white) / 255);
            pixels[i + 1] = (byte)((pixels[i + 1] * a + white) / 255);
            pixels[i + 2] = (byte)((pixels[i + 2] * a + white) / 255);
            pixels[i + 3] = 255;
        }

        return new RenderedBitmap(bgra.PixelWidth, bgra.PixelHeight, stride, pixels);
    }
}
