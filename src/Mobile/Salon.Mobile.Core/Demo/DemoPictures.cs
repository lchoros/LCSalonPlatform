using System.Buffers.Binary;
using System.IO.Compression;

namespace Salon.Mobile.Core.Demo;

/// <summary>
/// The demo salon's service pictures (ADR 0119): plain colour fades drawn in code, never a photograph and never a
/// download. Each is a small PNG carried in a <c>data:</c> address, so the demo shows a picture where a real salon has
/// one without a server; the app loads it with MAUI's own image loading like any other picture.
/// </summary>
public static class DemoPictures
{
    private const int Size = 96;

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>A soft rose to plum fade, for the brows.</summary>
    public static string Rose { get; } = Address(Fade((0xF6, 0xDD, 0xE4), (0xA8, 0x6A, 0x8E)));

    /// <summary>A mint to teal fade, for the nails.</summary>
    public static string Mint { get; } = Address(Fade((0xDD, 0xF3, 0xEC), (0x3F, 0x8F, 0x86)));

    /// <summary>
    /// An 8-bit RGB PNG of <paramref name="width"/> by <paramref name="height"/>, each pixel from <paramref name="pixel"/>:
    /// the signature, the header, the pixels deflated in one chunk, the end. Nothing filtered, nothing else written.
    /// </summary>
    public static byte[] Png(int width, int height, Func<int, int, (byte R, byte G, byte B)> pixel)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(pixel);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 2;

        var lines = new byte[height * (1 + (width * 3))];
        var at = 0;
        for (var y = 0; y < height; y++)
        {
            lines[at++] = 0;
            for (var x = 0; x < width; x++)
            {
                var (r, g, b) = pixel(x, y);
                lines[at++] = r;
                lines[at++] = g;
                lines[at++] = b;
            }
        }

        using var deflated = new MemoryStream();
        using (var zlib = new ZLibStream(deflated, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(lines);
        }

        using var png = new MemoryStream();
        png.Write(Signature);
        Chunk(png, "IHDR"u8, header);
        Chunk(png, "IDAT"u8, deflated.ToArray());
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static string Address(byte[] png)
    {
        return "data:image/png;base64," + Convert.ToBase64String(png);
    }

    /// <summary>From the top left corner to the bottom right one, the first colour into the second.</summary>
    private static byte[] Fade((byte R, byte G, byte B) from, (byte R, byte G, byte B) to)
    {
        return Png(Size, Size, (x, y) =>
        {
            var t = (x + y) / (2.0 * (Size - 1));
            return (Mix(from.R, to.R, t), Mix(from.G, to.G, t), Mix(from.B, to.B, t));
        });
    }

    private static byte Mix(byte from, byte to, double t)
    {
        return (byte)Math.Round(from + ((to - from) * t));
    }

    private static void Chunk(Stream png, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(type);
        png.Write(data);
        var crc = Crc(Crc(0xFFFFFFFFu, type), data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        png.Write(number);
    }

    /// <summary>The PNG's CRC-32 (ISO 3309), carried on from <paramref name="crc"/>.</summary>
    private static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}