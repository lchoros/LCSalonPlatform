using System.Buffers.Binary;

namespace Salon.Core.Pictures;

/// <summary>
/// The width and height of a picture in pixels, as its own first bytes say (ADR 0132). Read without decoding anything:
/// a PNG's first chunk, a JPEG's frame header, a WebP's first chunk in each of its three forms. The salon's logo is
/// shown in a box worked out from this shape, so the page keeps its place while the picture loads.
/// </summary>
public readonly record struct PictureSize(int Width, int Height)
{
    /// <summary>The size the bytes say, or null when they are not a JPEG, PNG or WebP whose size can be read.</summary>
    public static PictureSize? Read(ReadOnlySpan<byte> content)
    {
        var size = PictureRules.SniffContentType(content) switch
        {
            PictureRules.Png => ReadPng(content),
            PictureRules.Jpeg => ReadJpeg(content),
            PictureRules.WebP => ReadWebP(content),
            _ => null,
        };
        return size is { Width: > 0, Height: > 0 } ? size : null;
    }

    private static PictureSize? ReadPng(ReadOnlySpan<byte> content)
    {
        // The signature (8), the first chunk's length (4) and type (4), then IHDR's width and height (4 each).
        if (content.Length < 24 || !content[12..16].SequenceEqual("IHDR"u8))
        {
            return null;
        }

        return new PictureSize(BinaryPrimitives.ReadInt32BigEndian(content[16..]), BinaryPrimitives.ReadInt32BigEndian(content[20..]));
    }

    private static PictureSize? ReadJpeg(ReadOnlySpan<byte> content)
    {
        var at = 2;
        while (at + 4 <= content.Length)
        {
            if (content[at] != 0xFF)
            {
                return null;
            }

            var marker = content[at + 1];
            if (marker == 0xFF)
            {
                // Fill before a marker.
                at++;
                continue;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                // A marker with no segment after it.
                at += 2;
                continue;
            }

            if (marker is 0xD9 or 0xDA)
            {
                // The end, or the picture's data: no frame header came first.
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 2)..]);
            if (length < 2)
            {
                return null;
            }

            // A frame header: C0 to CF, except C4 (codes), C8 (reserved) and CC (arithmetic conditioning).
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (at + 9 > content.Length)
                {
                    return null;
                }

                var height = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 5)..]);
                var width = BinaryPrimitives.ReadUInt16BigEndian(content[(at + 7)..]);
                return new PictureSize(width, height);
            }

            at += 2 + length;
        }

        return null;
    }

    private static PictureSize? ReadWebP(ReadOnlySpan<byte> content)
    {
        if (content.Length < 20)
        {
            return null;
        }

        var chunk = content[12..16];
        if (chunk.SequenceEqual("VP8X"u8))
        {
            // Extended: the canvas's width and height less one, 24 bits each.
            if (content.Length < 30)
            {
                return null;
            }

            return new PictureSize(1 + ReadUInt24(content[24..]), 1 + ReadUInt24(content[27..]));
        }

        if (chunk.SequenceEqual("VP8L"u8))
        {
            // Lossless: a signature byte, then 14 bits each of width and height less one.
            if (content.Length < 25 || content[20] != 0x2F)
            {
                return null;
            }

            var bits = BinaryPrimitives.ReadUInt32LittleEndian(content[21..]);
            return new PictureSize((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }

        if (chunk.SequenceEqual("VP8 "u8))
        {
            // Lossy: a key frame's start code, then 14 bits each of width and height.
            if (content.Length < 30 || content[23] != 0x9D || content[24] != 0x01 || content[25] != 0x2A)
            {
                return null;
            }

            return new PictureSize(BinaryPrimitives.ReadUInt16LittleEndian(content[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(content[28..]) & 0x3FFF);
        }

        return null;
    }

    private static int ReadUInt24(ReadOnlySpan<byte> bytes) => bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
}