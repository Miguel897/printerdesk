using System.Runtime.InteropServices;

namespace PrinterDesk.Core.Pdfium;

/// <summary>Minimal P/Invoke surface of pdfium.dll (bblanchon.PDFium.Win32). Call only from <see cref="PdfiumThread"/>.</summary>
internal static unsafe partial class PdfiumNative
{
    private const string Lib = "pdfium";

    public const int BitmapBgrx = 3;
    public const int BitmapBgra = 4;

    // FPDF_SaveAsCopy flags.
    public const uint SaveNoIncremental = 1 << 1;

    /// <summary>FPDF_FILEWRITE: PDFium calls WriteBlock with each chunk of the saved file.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public delegate* unmanaged<FileWrite*, byte*, uint, int> WriteBlock; // size is a C "unsigned long": 32-bit on Windows
        public nint Stream; // GCHandle of the target Stream (our own field after the PDFium ones)
    }

    /// <summary>FPDF_FILEACCESS: PDFium reads the file through GetBlock.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FileAccess
    {
        public uint FileLength; // C "unsigned long"
        public delegate* unmanaged<nint, uint, byte*, uint, int> GetBlock;
        public nint Param; // pointer to the pinned file bytes
    }

    [LibraryImport(Lib)]
    public static partial nint FPDF_CreateNewDocument();

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDF_ImportPagesByIndex(nint dest, nint source, int[] indices, uint length, int index);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDF_SaveAsCopy(nint document, FileWrite* fileWrite, uint flags);

    [LibraryImport(Lib)]
    public static partial int FPDFPage_GetRotation(nint page);

    [LibraryImport(Lib)]
    public static partial void FPDFPage_SetRotation(nint page, int rotate);

    [LibraryImport(Lib)]
    public static partial nint FPDFPage_New(nint document, int pageIndex, double width, double height);

    [LibraryImport(Lib)]
    public static partial nint FPDFPageObj_NewImageObj(nint document);

    [LibraryImport(Lib)]
    public static partial void FPDFPageObj_Destroy(nint pageObject);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFImageObj_LoadJpegFileInline(nint* pages, int count, nint imageObject, FileAccess* file);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFImageObj_SetBitmap(nint* pages, int count, nint imageObject, nint bitmap);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFImageObj_SetMatrix(nint imageObject, double a, double b, double c, double d, double e, double f);

    [LibraryImport(Lib)]
    public static partial void FPDFPage_InsertObject(nint page, nint pageObject);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFPage_GenerateContent(nint page);

    /// <summary>Writes the document to <paramref name="target"/> with FPDF_SaveAsCopy.</summary>
    public static bool SaveTo(nint document, Stream target, uint flags)
    {
        var handle = GCHandle.Alloc(target);
        try
        {
            var fileWrite = new FileWrite { Version = 1, WriteBlock = &WriteBlock, Stream = GCHandle.ToIntPtr(handle) };
            return FPDF_SaveAsCopy(document, &fileWrite, flags);
        }
        finally
        {
            handle.Free();
        }
    }

    [UnmanagedCallersOnly]
    private static int WriteBlock(FileWrite* self, byte* data, uint size)
    {
        try
        {
            var stream = (Stream)GCHandle.FromIntPtr(self->Stream).Target!;
            stream.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
            return 1;
        }
        catch (Exception)
        {
            return 0; // exceptions must not cross into native code
        }
    }

    /// <summary>Loads JPEG bytes into an image object as is (DCTDecode, no recompression).</summary>
    public static bool LoadJpeg(nint page, nint imageObject, byte[] jpeg)
    {
        fixed (byte* data = jpeg)
        {
            var access = new FileAccess { FileLength = (uint)jpeg.Length, GetBlock = &GetBlock, Param = (nint)data };
            var pages = page;
            return FPDFImageObj_LoadJpegFileInline(&pages, 1, imageObject, &access);
        }
    }

    [UnmanagedCallersOnly]
    private static int GetBlock(nint param, uint position, byte* buffer, uint size)
    {
        // PDFium only asks for ranges inside FileLength; the bytes stay pinned for the whole call.
        Buffer.MemoryCopy((byte*)param + position, buffer, size, size);
        return 1;
    }

    /// <summary>Puts a decoded bitmap into an image object.</summary>
    public static bool SetBitmap(nint page, nint imageObject, nint bitmap)
    {
        var pages = page;
        return FPDFImageObj_SetBitmap(&pages, 1, imageObject, bitmap);
    }

    public const int RenderAnnotations = 0x01;
    public const int RenderPrinting = 0x800;

    public const uint ErrPassword = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }

    [LibraryImport(Lib)]
    public static partial void FPDF_InitLibrary();

    [LibraryImport(Lib)]
    public static partial nint FPDF_LoadMemDocument64(nint data, nuint size, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password);

    [LibraryImport(Lib)]
    public static partial uint FPDF_GetLastError();

    [LibraryImport(Lib)]
    public static partial void FPDF_CloseDocument(nint document);

    [LibraryImport(Lib)]
    public static partial int FPDF_GetPageCount(nint document);

    [LibraryImport(Lib)]
    public static partial int FPDF_GetPageSizeByIndexF(nint document, int pageIndex, out SizeF size);

    [LibraryImport(Lib)]
    public static partial nint FPDF_LoadPage(nint document, int pageIndex);

    [LibraryImport(Lib)]
    public static partial void FPDF_ClosePage(nint page);

    [LibraryImport(Lib)]
    public static partial nint FPDFBitmap_CreateEx(int width, int height, int format, nint firstScan, int stride);

    [LibraryImport(Lib)]
    public static partial int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, uint color);

    [LibraryImport(Lib)]
    public static partial void FPDFBitmap_Destroy(nint bitmap);

    [LibraryImport(Lib)]
    public static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [LibraryImport(Lib)]
    public static partial nint FPDFDOC_InitFormFillEnvironment(nint document, nint formInfo);

    [LibraryImport(Lib)]
    public static partial void FPDFDOC_ExitFormFillEnvironment(nint form);

    [LibraryImport(Lib)]
    public static partial void FORM_OnAfterLoadPage(nint page, nint form);

    [LibraryImport(Lib)]
    public static partial void FORM_OnBeforeClosePage(nint page, nint form);

    [LibraryImport(Lib)]
    public static partial void FPDF_FFLDraw(nint form, nint bitmap, nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
}
