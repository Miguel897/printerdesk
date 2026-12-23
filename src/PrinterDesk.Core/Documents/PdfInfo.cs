using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PrinterDesk.Core.Documents;

/// <summary>
/// Sets the document information (Creator, Producer, CreationDate) of a PDF that PDFium wrote: PDFium has no
/// API for it and always writes <c>/Creator(PDFium)</c>. The new Info dictionary is appended as an incremental
/// update (a new version of the Info object, an xref section and a trailer with /Prev), so the bytes PDFium wrote
/// are kept unchanged.
/// </summary>
public static partial class PdfInfo
{
    /// <summary>
    /// Returns <paramref name="pdf"/> with the update appended, or <paramref name="pdf"/> itself if its last
    /// trailer is not the classic kind PDFium writes (the metadata is not worth failing a save for).
    /// </summary>
    public static byte[] SetCreator(byte[] pdf, string creator, DateTimeOffset created)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var trailerAt = text.LastIndexOf("trailer", StringComparison.Ordinal);
        var startAt = text.LastIndexOf("startxref", StringComparison.Ordinal);
        if (trailerAt < 0 || startAt < trailerAt)
            return pdf;

        var trailer = text[trailerAt..startAt];
        var root = Root().Match(trailer);
        var size = Size().Match(trailer);
        var prev = StartXref().Match(text, startAt);
        if (!root.Success || !size.Success || !prev.Success)
            return pdf;

        // Reuse the Info object number if there is one, else add a new object.
        var info = Info().Match(trailer);
        var objectSize = int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture);
        var number = info.Success ? int.Parse(info.Groups[1].Value, CultureInfo.InvariantCulture) : objectSize;
        var newSize = Math.Max(objectSize, number + 1);
        var id = Id().Match(trailer);

        var update = new StringBuilder();
        update.Append(pdf[^1] is (byte)'\n' or (byte)'\r' ? "" : "\n");
        var objectAt = pdf.Length + update.Length;
        update.Append(CultureInfo.InvariantCulture,
            $"{number} 0 obj\n<</Creator({Escape(creator)})/Producer(PDFium)/CreationDate({Date(created)})>>\nendobj\n");
        var xrefAt = pdf.Length + update.Length;
        update.Append(CultureInfo.InvariantCulture, $"xref\n0 1\n0000000000 65535 f\r\n{number} 1\n{objectAt:D10} 00000 n\r\n"); // 0 first: some readers expect it
        update.Append(CultureInfo.InvariantCulture,
            $"trailer\n<</Size {newSize}/Root {root.Groups[1].Value}/Info {number} 0 R/Prev {prev.Groups[1].Value}{(id.Success ? id.Value : "")}>>\n");
        update.Append(CultureInfo.InvariantCulture, $"startxref\n{xrefAt}\n%%EOF\n");

        return [.. pdf, .. Encoding.Latin1.GetBytes(update.ToString())];
    }

    /// <summary>A PDF literal string body: printable ASCII only, with ( ) \ escaped.</summary>
    private static string Escape(string value)
    {
        var result = new StringBuilder();
        foreach (var c in value.Where(c => c is >= ' ' and <= '~'))
            result.Append(c is '(' or ')' or '\\' ? "\\" + c : c.ToString());
        return result.ToString();
    }

    /// <summary>PDF date: D:YYYYMMDDHHmmSS+HH'mm'.</summary>
    private static string Date(DateTimeOffset value)
    {
        var offset = value.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        offset = offset.Duration();
        return string.Create(CultureInfo.InvariantCulture, $"D:{value:yyyyMMddHHmmss}{sign}{offset.Hours:D2}'{offset.Minutes:D2}'");
    }

    [GeneratedRegex(@"/Root\s+(\d+\s+\d+\s+R)")]
    private static partial Regex Root();

    [GeneratedRegex(@"/Info\s+(\d+)\s+0\s+R")]
    private static partial Regex Info();

    [GeneratedRegex(@"/Size\s+(\d+)")]
    private static partial Regex Size();

    [GeneratedRegex(@"/ID\s*\[[^\]]*\]")]
    private static partial Regex Id();

    [GeneratedRegex(@"\Gstartxref\s+(\d+)")]
    private static partial Regex StartXref();
}
