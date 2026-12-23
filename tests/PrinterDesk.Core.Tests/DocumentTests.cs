using System.Buffers.Binary;
using System.IO.Compression;
using PrinterDesk.Core.Pdfium;
using PrinterDesk.Core.Documents;
using PrinterDesk.Core.Scanning;
using PrinterDesk.Core.Settings;

namespace PrinterDesk.Core.Tests;

public class DocumentTests
{
    [Fact]
    public async Task Pdf_has_one_page_per_scan_sized_by_dpi_and_rotated()
    {
        using var temp = new TempFolder();
        var session = new WorkingSession(temp.Path);
        var jpeg = Fixture.Bytes("page.jpg"); // 150x210 px
        var first = session.AddPage(jpeg, dpi: 150);
        var second = session.AddPage(jpeg, dpi: 150);
        second.Rotate(90);
        var pdfPath = Path.Combine(temp.Path, "out.pdf");

        using var pdfs = new PdfSources();
        PdfExporter.Export([first, second], pdfPath, pdfs, OpenFileTests.NoDecoder);

        using var pdf = await PdfiumDocument.OpenAsync(File.ReadAllBytes(pdfPath));
        Assert.Equal(2, pdf.PageCount);
        Assert.Equal(72, pdf.PageSizes[0].Width, precision: 1);  // 150 px @ 150 dpi = 1 in
        Assert.Equal(100.8, pdf.PageSizes[0].Height, precision: 1);
        Assert.Equal((100.8, 72), (Math.Round(pdf.PageSizes[1].Width, 1), Math.Round(pdf.PageSizes[1].Height, 1))); // turned
        // Embedded as is: the scan's JPEG bytes appear unchanged in the file (no recompression).
        Assert.True(File.ReadAllBytes(pdfPath).AsSpan().IndexOf(jpeg) >= 0);
        // The app is named as the creator (appended as an incremental update after PDFium's own Info).
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdfPath));
        Assert.Contains("/Creator(PrinterDesk)/Producer(PDFium)", text);
        Assert.Matches(@"/Info 3 0 R/Prev \d+", text);
        Assert.False(File.Exists(pdfPath + ".tmp"));
    }

    [Fact]
    public void Pdf_info_update_points_at_the_new_info_object()
    {
        var original = "%PDF-1.7\n1 0 obj\n<</Type/Catalog>>\nendobj\nxref\n0 2\n0000000000 65535 f\r\n0000000009 00000 n\r\n" +
                       "trailer\n<<\n/Root 1 0 R\n/Size 2/ID[<AB><AB>]>>\nstartxref\n42\n%%EOF\n";
        var bytes = System.Text.Encoding.Latin1.GetBytes(original);

        var updated = System.Text.Encoding.Latin1.GetString(PdfInfo.SetCreator(bytes, "A (b)", new DateTimeOffset(2026, 12, 23, 10, 5, 0, TimeSpan.FromHours(1))));

        Assert.StartsWith(original, updated);
        var objectAt = updated.IndexOf("2 0 obj", original.Length, StringComparison.Ordinal);
        Assert.Contains("<</Creator(A \\(b\\))/Producer(PDFium)/CreationDate(D:20261223100500+01'00')>>", updated);
        Assert.Contains($"xref\n0 1\n0000000000 65535 f\r\n2 1\n{objectAt:D10} 00000 n\r\n", updated);
        Assert.Contains("/Size 3/Root 1 0 R/Info 2 0 R/Prev 42/ID[<AB><AB>]>>", updated);
        var xrefAt = updated.LastIndexOf("xref\n0 1", StringComparison.Ordinal);
        Assert.EndsWith($"startxref\n{xrefAt}\n%%EOF\n", updated);
        // Anything without a classic trailer is left alone.
        var noTrailer = bytes[..10];
        Assert.Same(noTrailer, PdfInfo.SetCreator(noTrailer, "A", DateTimeOffset.Now));
    }

    [Fact]
    public void Failed_pdf_save_leaves_no_temp_file()
    {
        using var temp = new TempFolder();
        var session = new WorkingSession(temp.Path);
        var page = session.AddPage(Fixture.Bytes("page.jpg"), dpi: 150);
        var target = Path.Combine(temp.Path, "out.pdf");
        Directory.CreateDirectory(target); // the move over it fails

        using var pdfs = new PdfSources();
        Assert.ThrowsAny<Exception>(() => PdfExporter.Export([page], target, pdfs, OpenFileTests.NoDecoder));
        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public async Task Png_pages_are_decoded_by_the_app_and_embedded_without_transparency()
    {
        using var temp = new TempFolder();
        var png = Path.Combine(temp.Path, "picture.png");
        File.WriteAllBytes(png, Png(40, 20, dpi: 96));
        using var pdfs = new PdfSources();
        var session = new WorkingSession(Path.Combine(temp.Path, "session"));
        var page = Assert.Single(await DocumentImporter.ImportAsync(png, session, pdfs));
        var output = Path.Combine(temp.Path, "out.pdf");

        // Stand-in for the app's WPF decoder: left half red, right half "transparent" already blended to white.
        PdfExporter.Export([page], output, pdfs, path =>
        {
            var pixels = new byte[40 * 4 * 20];
            for (var i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = i / 4 % 40 < 20 ? ((byte)0, (byte)0, (byte)255, (byte)255) : ((byte)255, (byte)255, (byte)255, (byte)255);
            return new RenderedBitmap(40, 20, 160, pixels);
        });

        using var pdf = await PdfiumDocument.OpenAsync(File.ReadAllBytes(output));
        Assert.Equal((30, 15), (pdf.PageSizes[0].Width, pdf.PageSizes[0].Height)); // 40 × 20 px at 96 dpi
        var bitmap = await pdf.RenderAsync(0, 0, 40, 20, forPrinting: false);
        Assert.Equal((0, 0, 255), (bitmap.Pixels[10 * 160 + 5 * 4], bitmap.Pixels[10 * 160 + 5 * 4 + 1], bitmap.Pixels[10 * 160 + 5 * 4 + 2]));
        Assert.Equal(255, bitmap.Pixels[10 * 160 + 35 * 4]);
        Assert.DoesNotContain("/SMask", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output)));
    }

    [Fact]
    public void Image_info_reads_jpeg_and_png_headers()
    {
        using var temp = new TempFolder();
        var png = Path.Combine(temp.Path, "a.png");
        File.WriteAllBytes(png, Png(7, 3, dpi: 300));
        var notImage = Path.Combine(temp.Path, "b.png");
        File.WriteAllText(notImage, "not an image");

        var jpeg = ImageInfo.Read(Fixture.PathOf("page.jpg"));
        var info = ImageInfo.Read(png);

        Assert.Equal((150, 210, true), (jpeg.Width, jpeg.Height, jpeg.IsJpeg));
        Assert.Equal((7, 3, false), (info.Width, info.Height, info.IsJpeg));
        Assert.Equal(300, info.Dpi, precision: 0);
        Assert.Throws<InvalidDataException>(() => ImageInfo.Read(notImage));

        // A damaged chunk length near int.MaxValue must not overflow the bounds check.
        var damaged = Path.Combine(temp.Path, "c.png");
        File.WriteAllBytes(damaged, [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0x7F, 0xFF, 0xFF, 0xF0, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 0]);
        Assert.Throws<InvalidDataException>(() => ImageInfo.Read(damaged));
    }

    /// <summary>A valid RGB PNG of the given size, white, with a pHYs chunk.</summary>
    private static byte[] Png(int width, int height, double dpi)
    {
        using var output = new MemoryStream();
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var header = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
            System.Text.Encoding.ASCII.GetBytes(type).CopyTo(header, 4);
            output.Write(header);
            output.Write(data);
            var crc = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32([.. header.AsSpan(4), .. data]));
            output.Write(crc);
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        Chunk("IHDR", ihdr);
        var phys = new byte[9];
        var perMetre = (uint)Math.Round(dpi / 0.0254);
        BinaryPrimitives.WriteUInt32BigEndian(phys, perMetre);
        BinaryPrimitives.WriteUInt32BigEndian(phys.AsSpan(4), perMetre);
        phys[8] = 1;
        Chunk("pHYs", phys);
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                z.WriteByte(0); // filter: none
                z.Write(Enumerable.Repeat((byte)255, width * 3).ToArray());
            }
        }
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
        return output.ToArray();
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    [Fact]
    public void Exporting_no_pages_fails()
    {
        using var temp = new TempFolder();

        using var pdfs = new PdfSources();

        Assert.Throws<InvalidOperationException>(() => PdfExporter.Export([], Path.Combine(temp.Path, "out.pdf"), pdfs, OpenFileTests.NoDecoder));
    }

    [Fact]
    public void Session_restores_page_order_and_rotation()
    {
        using var temp = new TempFolder();
        var session = new WorkingSession(temp.Path);
        var a = session.AddPage(Fixture.Bytes("page.jpg"), 150);
        var b = session.AddPage(Fixture.Bytes("page.jpg"), 300);
        b.Rotate(-90);
        session.Save([b, a], isDirty: true);

        var (pages, dirty) = new WorkingSession(temp.Path).Load();

        Assert.True(dirty);
        Assert.Equal([b.FilePath, a.FilePath], pages.Select(p => p.FilePath));
        Assert.Equal(270, pages[0].Rotation);
        Assert.Equal(300, pages[0].Dpi);
    }

    [Fact]
    public void Session_skips_missing_files_and_clear_removes_everything()
    {
        using var temp = new TempFolder();
        var session = new WorkingSession(temp.Path);
        var a = session.AddPage(Fixture.Bytes("page.jpg"), 150);
        var b = session.AddPage(Fixture.Bytes("page.jpg"), 150);
        session.Save([a, b], isDirty: true);
        session.DeletePage(a);

        Assert.Single(session.Load().Pages);

        session.Clear();
        Assert.Empty(Directory.EnumerateFiles(temp.Path));
        Assert.Empty(session.Load().Pages);
    }

    [Fact]
    public void Settings_round_trip_and_default_to_150_dpi()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(Path.Combine(temp.Path, "sub", "settings.json"));

        Assert.Equal(150, store.Load().Scan.Dpi);

        store.Save(new AppSettings
        {
            ScannerUri = "http://192.168.1.130/eSCL/",
            Scan = new ScanOptions { Source = ScanSource.Feeder, Dpi = 300, Color = ColorMode.Grayscale },
        });
        var loaded = store.Load();

        Assert.Equal("http://192.168.1.130/eSCL/", loaded.ScannerUri);
        Assert.Equal(new ScanOptions { Source = ScanSource.Feeder, Dpi = 300, Color = ColorMode.Grayscale }, loaded.Scan);
        Assert.Contains("\"Grayscale\"", File.ReadAllText(store.Path));
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "settings.json");
        File.WriteAllText(path, "{ not json");

        Assert.Equal(150, new SettingsStore(path).Load().Scan.Dpi);
    }
}
