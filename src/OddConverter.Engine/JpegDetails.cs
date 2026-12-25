using System.Buffers.Binary;

namespace OddConverter.Engine;

/// <summary>Takes details out of a JPG and leaves the picture exactly as it is, because encoding it again would cost some of its quality.</summary>
internal static class JpegDetails
{
    private const ushort Turned = 0x0112, Place = 0x8825;

    /// <summary>Whether this is only about what is written in a JPG, and not about its picture.</summary>
    public static bool IsEnough(Source source, Format target, Options options) =>
        source.Format == Formats.Jpg && target == Formats.Jpg && (options.KeepPicture || options.LeaveSame) && (options.RemoveLocation || options.RemoveDetails)
        && (options with { RemoveLocation = false, RemoveDetails = false }).OnlyChangesFormat;

    /// <param name="all">Everything that is written in it, instead of only where it was taken.</param>
    /// <returns>Null when it is put together in a way that this does not know. Then it has to be made anew.</returns>
    public static byte[]? Remove(byte[] jpg, bool all)
    {
        if (!jpg.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]))
            return null;
        using var file = new MemoryStream(jpg.Length);
        file.Write([0xFF, 0xD8]);
        int at = 2;
        while (at + 1 < jpg.Length)
        {
            if (jpg[at] != 0xFF)
                return null;
            byte marker = jpg[at + 1];
            if (marker == 0xFF)
            {
                at++; // these may be repeated
                continue;
            }

            if (marker == 0xD9)
            {
                // Phones put more behind it: a second picture, or a short video. Those have details of their own.
                file.Write([0xFF, 0xD9]);
                return file.ToArray();
            }

            if (marker is 0 or 0x01 or (>= 0xD0 and <= 0xD8) || at + 4 > jpg.Length || BinaryPrimitives.ReadUInt16BigEndian(jpg.AsSpan(at + 2)) is var length && (length < 2 || at + 2 + length > jpg.Length))
                return null;
            var content = jpg.AsSpan(at + 4, length - 2);
            if (marker is (>= 0xE0 and <= 0xEF) or 0xFE)
            {
                if (Clean(marker, content, all) is not { } clean)
                    return null;
                if (clean.Length > 0)
                    Write(file, marker, clean);
            }
            else
            {
                file.Write(jpg.AsSpan(at, 2 + length));
            }

            at += 2 + length;
            if (marker != 0xDA)
                continue;
            // The picture itself, up to the next real marker.
            int from = at;
            while (at + 1 < jpg.Length && (jpg[at] != 0xFF || jpg[at + 1] is 0 or (>= 0xD0 and <= 0xD7)))
                at++;
            file.Write(jpg.AsSpan(from, at - from));
        }

        return null;
    }

    private static void Write(MemoryStream file, byte marker, ReadOnlySpan<byte> content)
    {
        Span<byte> head = [0xFF, marker, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(head[2..], (ushort)(content.Length + 2));
        file.Write(head);
        file.Write(content);
    }

    /// <returns>What is left of it, which can be nothing. Null when nobody can tell what is in it.</returns>
    private static byte[]? Clean(byte marker, ReadOnlySpan<byte> content, bool all)
    {
        // How colors are stored, and the color profile. Without them the photo would look different.
        if (marker is 0xE0 or 0xEE || marker == 0xE2 && content.StartsWith("ICC_PROFILE\0"u8))
            return content.ToArray();
        if (marker == 0xE1 && content.StartsWith("Exif\0\0"u8))
        {
            var exif = content.ToArray();
            if (!all)
                return RemovePlace(exif.AsSpan(6)) ? exif : null;
            // Without this one, a photo that was taken upright would lie on its side.
            return TurnOf(exif.AsSpan(6)) is > 1 and <= 8 and var turn
                ? [.. "Exif\0\0"u8, (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, Turned & 0xFF, Turned >> 8, 3, 0, 1, 0, 0, 0, (byte)turn, 0, 0, 0, 0, 0, 0, 0]
                : [];
        }

        if (all)
            return [];
        ReadOnlySpan<byte> xmp = "http://ns.adobe.com/xap/1.0/\0"u8;
        if (marker == 0xE1 && content.StartsWith(xmp))
            return Images.WithoutLocation(content[xmp.Length..].ToArray()) is { } clean && clean.Length + xmp.Length < 65_000 ? [.. xmp, .. clean] : [];
        // Long XMP, names of cities, what belongs to the pictures behind the first, and signatures, which would not be right anymore.
        bool mayTell = marker is 0xED or 0xEB || marker == 0xE1 && content.StartsWith("http://ns.adobe.com/xmp/extension/"u8) || marker == 0xE2 && content.StartsWith("MPF\0"u8);
        return mayTell ? [] : content.ToArray();
    }

    private static bool? IsLittle(ReadOnlySpan<byte> tiff) => tiff.StartsWith("II*\0"u8) ? true : tiff.StartsWith("MM\0*"u8) ? false : null;

    private static uint Number(ReadOnlySpan<byte> from, bool isLittle, int bytes) => (bytes, isLittle) switch
    {
        (2, true) => BinaryPrimitives.ReadUInt16LittleEndian(from),
        (2, false) => BinaryPrimitives.ReadUInt16BigEndian(from),
        (_, true) => BinaryPrimitives.ReadUInt32LittleEndian(from),
        _ => BinaryPrimitives.ReadUInt32BigEndian(from),
    };

    /// <summary>Where the entry with this tag is in the first list, and how many there are.</summary>
    private static (int Entry, int First, int Count)? Find(ReadOnlySpan<byte> tiff, bool isLittle, ushort tag)
    {
        if (tiff.Length < 14 || Number(tiff[4..], isLittle, 4) is var list && list > tiff.Length - 6)
            return null;
        int count = (int)Number(tiff[(int)list..], isLittle, 2), first = (int)list + 2;
        if (first + count * 12 + 4 > tiff.Length)
            return null;
        for (int i = 0; i < count; i++)
            if (Number(tiff[(first + i * 12)..], isLittle, 2) == tag)
                return (first + i * 12, first, count);
        return (-1, first, count);
    }

    private static uint TurnOf(ReadOnlySpan<byte> tiff) =>
        IsLittle(tiff) is { } isLittle && Find(tiff, isLittle, Turned) is { Entry: >= 0 } found ? Number(tiff[(found.Entry + 8)..], isLittle, 2) : 1;

    /// <summary>Wipes the place, and nothing else moves.</summary>
    private static bool RemovePlace(Span<byte> tiff)
    {
        if (IsLittle(tiff) is not { } isLittle || Find(tiff, isLittle, Place) is not { } found)
            return false;
        if (found.Entry < 0)
            return true;
        int list = (int)Math.Min(int.MaxValue, Number(tiff[(found.Entry + 8)..], isLittle, 4));
        if (list > tiff.Length - 2)
            return false;
        int count = (int)Number(tiff[list..], isLittle, 2);
        if (list + 2 + count * 12L > tiff.Length)
            return false;
        for (int i = 0; i < count; i++)
        {
            var entry = tiff.Slice(list + 2 + i * 12, 12);
            uint type = Number(entry[2..], isLittle, 2);
            long size = (type switch { 3 or 8 => 2L, 4 or 9 or 11 => 4, 5 or 10 or 12 => 8, _ => 1 }) * Number(entry[4..], isLittle, 4);
            uint where = Number(entry[8..], isLittle, 4);
            if (size > 4)
            {
                if (where + size > tiff.Length)
                    return false;
                tiff.Slice((int)where, (int)size).Clear();
            }
        }

        tiff.Slice(list, 2 + count * 12).Clear();
        // The entries behind it move up, and with them what says where the next list is.
        int end = found.First + found.Count * 12 + 4;
        tiff[(found.Entry + 12)..end].CopyTo(tiff[found.Entry..]);
        tiff.Slice(end - 12, 12).Clear();
        var total = tiff.Slice(found.First - 2, 2);
        if (isLittle)
            BinaryPrimitives.WriteUInt16LittleEndian(total, (ushort)(found.Count - 1));
        else
            BinaryPrimitives.WriteUInt16BigEndian(total, (ushort)(found.Count - 1));
        return true;
    }
}
