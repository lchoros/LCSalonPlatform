using System.Buffers.Binary;
using Salon.Core.Pictures;

namespace Salon.Tests.Unit.Core;

/// <summary>
/// The width and height a picture says it has, read from its first bytes (ADR 0132): the salon's logo is shown in a box
/// worked out from its shape, so the header keeps its place while the picture loads. Nothing is decoded; a file whose
/// size cannot be read is not taken as a logo.
/// </summary>
public class PictureSizeTests
{
    [Fact]
    public void A_png_says_its_size_in_its_first_chunk()
    {
        PictureSize.Read(Png(1200, 120)).ShouldBe(new PictureSize(1200, 120));
    }

    [Fact]
    public void A_jpeg_says_its_size_in_its_frame_header_after_any_other_segments()
    {
        PictureSize.Read(Jpeg(0xC0, 300, 600)).ShouldBe(new PictureSize(300, 600));
        PictureSize.Read(Jpeg(0xC2, 640, 480)).ShouldBe(new PictureSize(640, 480), "a progressive JPEG too");
    }

    [Fact]
    public void A_webp_says_its_size_in_each_of_its_three_forms()
    {
        PictureSize.Read(WebPLossy(400, 100)).ShouldBe(new PictureSize(400, 100));
        PictureSize.Read(WebPLossless(333, 77)).ShouldBe(new PictureSize(333, 77));
        PictureSize.Read(WebPExtended(1200, 300)).ShouldBe(new PictureSize(1200, 300));
    }

    [Fact]
    public void Bytes_that_are_no_picture_a_cut_off_header_or_a_size_of_nothing_have_no_size()
    {
        PictureSize.Read([]).ShouldBeNull();
        PictureSize.Read("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>"u8).ShouldBeNull();
        PictureSize.Read(Png(10, 10).AsSpan(0, 20)).ShouldBeNull("cut off inside the first chunk");
        PictureSize.Read(Png(0, 10)).ShouldBeNull();
        PictureSize.Read([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01]).ShouldBeNull("a JPEG with no frame header");
        PictureSize.Read(Jpeg(0xC4, 300, 600)).ShouldBeNull("C4 is a table of codes, not a frame");
        byte[] riff = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. "ABCD"u8, 0, 0, 0, 0];
        PictureSize.Read(riff).ShouldBeNull("a WebP whose first chunk is none of the three");
    }

    /// <summary>The signature and the IHDR chunk of a PNG; the size reader needs no more.</summary>
    internal static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        bytes[24] = 8;
        bytes[25] = 6;
        return bytes;
    }

    /// <summary>A JPEG's start, a JFIF segment, then a frame header of the given kind.</summary>
    private static byte[] Jpeg(byte frame, int width, int height)
    {
        byte[] start = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00];
        var header = new byte[19];
        header[0] = 0xFF;
        header[1] = frame;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), 17);
        header[4] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(5), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(7), (ushort)width);
        header[9] = 3;
        return [.. start, .. header, 0xFF, 0xD9];
    }

    private static byte[] WebP(ReadOnlySpan<byte> chunk, byte[] data)
    {
        byte[] head = [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8, .. chunk, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(16), data.Length);
        byte[] all = [.. head, .. data];
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(4), all.Length - 8);
        return all;
    }

    private static byte[] WebPLossy(int width, int height)
    {
        var data = new byte[10];
        data[3] = 0x9D;
        data[4] = 0x01;
        data[5] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(6), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)height);
        return WebP("VP8 "u8, data);
    }

    private static byte[] WebPLossless(int width, int height)
    {
        var bits = (uint)(width - 1) | ((uint)(height - 1) << 14);
        var data = new byte[5];
        data[0] = 0x2F;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(1), bits);
        return WebP("VP8L"u8, data);
    }

    private static byte[] WebPExtended(int width, int height)
    {
        var data = new byte[10];
        data[0] = 0x10;
        data[4] = (byte)(width - 1);
        data[5] = (byte)((width - 1) >> 8);
        data[6] = (byte)((width - 1) >> 16);
        data[7] = (byte)(height - 1);
        data[8] = (byte)((height - 1) >> 8);
        data[9] = (byte)((height - 1) >> 16);
        return WebP("VP8X"u8, data);
    }
}