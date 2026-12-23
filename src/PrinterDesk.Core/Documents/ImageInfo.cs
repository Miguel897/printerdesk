using System.Buffers.Binary;

namespace PrinterDesk.Core.Documents;

/// <summary>Pixel size and declared resolution of a JPEG or PNG, read from its headers (no decoding).</summary>
public sealed record ImageInfo(int Width, int Height, double Dpi, bool IsJpeg)
{
    /// <summary>Reads the headers of <paramref name="path"/>. Throws <see cref="InvalidDataException"/> if it is not a JPEG or PNG.</summary>
    public static ImageInfo Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return bytes is [0xFF, 0xD8, ..] ? Jpeg(bytes)
            : bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]) ? Png(bytes)
            : throw new InvalidDataException("Not a JPEG or PNG image.");
    }

    /// <summary>Walks the JPEG markers: JFIF APP0 gives the density, the first SOFn the size.</summary>
    private static ImageInfo Jpeg(byte[] b)
    {
        double dpi = 0;
        var i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF)
                break;
            var marker = b[i + 1];
            if (marker == 0xFF) // fill byte
            {
                i++;
                continue;
            }
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) // markers without a length
            {
                i += 2;
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i + 2));
            var segment = b.AsSpan(i + 4, Math.Min(Math.Max(length - 2, 0), b.Length - i - 4));
            if (marker == 0xE0 && segment.Length >= 12 && segment.StartsWith("JFIF\0"u8))
            {
                var units = segment[7];
                var density = BinaryPrimitives.ReadUInt16BigEndian(segment[8..]);
                dpi = units switch { 1 => density, 2 => Math.Round(density * 2.54), _ => 0 }; // dpcm stores 300 dpi as 118
            }
            // SOF0–SOF15 except DHT (C4), JPG (C8) and DAC (CC).
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && segment.Length >= 5)
            {
                var height = BinaryPrimitives.ReadUInt16BigEndian(segment[1..]);
                var width = BinaryPrimitives.ReadUInt16BigEndian(segment[3..]);
                if (width == 0 || height == 0)
                    break;
                return new ImageInfo(width, height, dpi, IsJpeg: true);
            }
            if (marker == 0xDA) // start of scan before any SOF
                break;
            i += 2 + length;
        }

        throw new InvalidDataException("The JPEG image is damaged or not supported.");
    }

    /// <summary>IHDR gives the size, pHYs (pixels per metre) the resolution.</summary>
    private static ImageInfo Png(byte[] b)
    {
        int width = 0, height = 0;
        double dpi = 0;
        for (var i = 8; i + 8 <= b.Length;)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i));
            var type = b.AsSpan(i + 4, 4);
            if (length < 0 || length > b.Length - i - 8) // no overflow on huge declared lengths
                break;
            var data = b.AsSpan(i + 8, length);
            if (type.SequenceEqual("IHDR"u8) && length >= 8)
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
            }
            else if (type.SequenceEqual("pHYs"u8) && length >= 9 && data[8] == 1)
            {
                dpi = Math.Round(BinaryPrimitives.ReadUInt32BigEndian(data) * 0.0254); // 96 dpi is stored as 3780/m
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                break; // pHYs must come before the image data
            }
            i += 12 + length;
        }

        return width > 0 && height > 0
            ? new ImageInfo(width, height, dpi, IsJpeg: false)
            : throw new InvalidDataException("The PNG image is damaged.");
    }
}
