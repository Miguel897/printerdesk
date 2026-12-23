using System.Runtime.InteropServices;
using PrinterDesk.Core.Pdfium;

namespace PrinterDesk.Core.Documents;

/// <summary>
/// Builds a PDF with one page per document page, with PDFium. Scanned JPEGs are embedded as is (no
/// recompression); pages of opened PDFs are copied as they are (vector text and graphics stay sharp).
/// </summary>
public static class PdfExporter
{
    /// <param name="decodeImage">
    /// Decodes a non-JPEG image (PNG) to BGRA pixels on an opaque white background; PDFium cannot read PNG.
    /// </param>
    public static void Export(IEnumerable<DocumentPage> pages, string path, PdfSources pdfs, Func<string, RenderedBitmap> decodeImage)
    {
        var list = pages.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("There are no pages to export.");

        // Open the source PDFs before switching to the PDFium thread (PdfSources must not be awaited there).
        var sources = list.Where(p => p.IsPdf).Select(p => p.FilePath).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p, pdfs.Get, StringComparer.OrdinalIgnoreCase);
        // Read and decode images here too, so the PDFium thread only does PDFium work.
        var images = list.Where(p => !p.IsPdf).Select(p => p.FilePath).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p, p => LoadImage(p, decodeImage), StringComparer.OrdinalIgnoreCase);

        var output = new MemoryStream();
        PdfiumThread.Invoke(() => Build(list, sources, images, output)).GetAwaiter().GetResult();

        var bytes = PdfInfo.SetCreator(output.ToArray(), "PrinterDesk", DateTimeOffset.Now);

        // Written next to the target and moved over it, so a failed save never leaves a half-written PDF.
        var temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            DeleteQuietly(temp);
            throw;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original error is the one worth reporting.
        }
    }

    private sealed record Image(ImageInfo Info, byte[]? Jpeg, RenderedBitmap? Bitmap);

    private static Image LoadImage(string path, Func<string, RenderedBitmap> decodeImage)
    {
        var info = ImageInfo.Read(path);
        return info.IsJpeg ? new Image(info, File.ReadAllBytes(path), null) : new Image(info, null, decodeImage(path));
    }

    private static void Build(List<DocumentPage> pages, Dictionary<string, PdfiumDocument> sources, Dictionary<string, Image> images, Stream output)
    {
        var document = PdfiumNative.FPDF_CreateNewDocument();
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                var page = pages[i];
                if (page.PdfPageIndex is { } index)
                {
                    if (!PdfiumNative.FPDF_ImportPagesByIndex(document, sources[page.FilePath].Handle, [index], 1, i))
                        throw new InvalidOperationException($"Page {index + 1} of {Path.GetFileName(page.FilePath)} could not be copied.");
                    WithPage(document, i, p => PdfiumNative.FPDFPage_SetRotation(p, (PdfiumNative.FPDFPage_GetRotation(p) + page.Rotation / 90) % 4));
                }
                else
                {
                    AddImagePage(document, i, page, images[page.FilePath]);
                }
            }

            if (!PdfiumNative.SaveTo(document, output, PdfiumNative.SaveNoIncremental))
                throw new IOException("PDFium could not write the document.");
        }
        finally
        {
            PdfiumNative.FPDF_CloseDocument(document);
        }
    }

    /// <summary>A page the size of the scan (pixels / dpi = inches, 72 points per inch) filled by the image.</summary>
    private static void AddImagePage(nint document, int index, DocumentPage page, Image image)
    {
        var width = image.Info.Width * 72.0 / page.Dpi;
        var height = image.Info.Height * 72.0 / page.Dpi;
        var pdfPage = PdfiumNative.FPDFPage_New(document, index, width, height);
        if (pdfPage == 0)
            throw new InvalidOperationException("A page could not be created.");
        try
        {
            var picture = PdfiumNative.FPDFPageObj_NewImageObj(document);
            if (!(image.Jpeg is { } jpeg ? PdfiumNative.LoadJpeg(pdfPage, picture, jpeg) : SetBitmap(pdfPage, picture, image.Bitmap!)))
            {
                PdfiumNative.FPDFPageObj_Destroy(picture);
                throw new InvalidOperationException($"{Path.GetFileName(page.FilePath)} could not be added.");
            }

            PdfiumNative.FPDFImageObj_SetMatrix(picture, width, 0, 0, height, 0, 0);
            PdfiumNative.FPDFPage_InsertObject(pdfPage, picture); // the page owns it from here
            if (!PdfiumNative.FPDFPage_GenerateContent(pdfPage))
                throw new InvalidOperationException($"{Path.GetFileName(page.FilePath)} could not be added.");
            PdfiumNative.FPDFPage_SetRotation(pdfPage, page.Rotation / 90 % 4);
        }
        finally
        {
            PdfiumNative.FPDF_ClosePage(pdfPage);
        }
    }

    /// <summary>BGRx: the decoder already blended any transparency onto white, so no soft mask is written.</summary>
    private static bool SetBitmap(nint pdfPage, nint picture, RenderedBitmap source)
    {
        var handle = GCHandle.Alloc(source.Pixels, GCHandleType.Pinned);
        var bitmap = PdfiumNative.FPDFBitmap_CreateEx(source.Width, source.Height, PdfiumNative.BitmapBgrx, handle.AddrOfPinnedObject(), source.Stride);
        try
        {
            return bitmap != 0 && PdfiumNative.SetBitmap(pdfPage, picture, bitmap);
        }
        finally
        {
            if (bitmap != 0)
                PdfiumNative.FPDFBitmap_Destroy(bitmap);
            handle.Free();
        }
    }

    private static void WithPage(nint document, int index, Action<nint> action)
    {
        var page = PdfiumNative.FPDF_LoadPage(document, index);
        if (page == 0)
            throw new InvalidOperationException($"Page {index + 1} could not be loaded.");
        try
        {
            action(page);
        }
        finally
        {
            PdfiumNative.FPDF_ClosePage(page);
        }
    }
}
