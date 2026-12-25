using System.Buffers.Binary;

namespace OddConverter.Engine;

/// <summary>
/// Camera, date and place in a TIFF. The picture library leaves them out there. The details of a photo are a small TIFF
/// themselves, so they only have to be put from one into the other.
/// </summary>
internal static class TiffDetails
{
    private const ushort Exif = 0x8769, Place = 0x8825;

    /// <summary>What it shows, maker, model, program, date, author and rights. The rest is about how the pixels are stored.</summary>
    private static readonly ushort[] Kept = [0x010E, 0x010F, 0x0110, 0x0131, 0x0132, 0x013B, 0x8298];
    private static readonly int[] Sizes = [0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8];

    /// <param name="Data">With the lowest byte first.</param>
    private sealed record Entry(ushort Tag, ushort Type, uint Count, byte[] Data);

    private sealed record Details(List<Entry> Main, List<Entry> Exif, List<Entry> Place);

    /// <summary>The details of the first picture, as other formats have them. Null when there are none.</summary>
    public static byte[]? Read(byte[] tiff)
    {
        if (Collect(tiff) is not { } details || details.Main.Count + details.Exif.Count + details.Place.Count == 0)
            return null;
        using var file = new MemoryStream();
        file.Write("Exif\0\0"u8);
        file.Write([(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0]);
        WriteAll(file, details.Main, details, 0, start: 6, isLittle: true);
        return file.ToArray();
    }

    /// <summary>Puts them into the first picture of a TIFF.</summary>
    /// <param name="exif">As other formats have them.</param>
    public static byte[] Add(byte[] tiff, byte[] exif)
    {
        if (IsLittle(tiff) is not { } isLittle || Collect(exif.AsSpan().StartsWith("Exif\0\0"u8) ? exif[6..] : exif) is not { } details)
            return tiff;
        try
        {
            var own = Directory(tiff, Number(tiff.AsSpan(4), isLittle), isLittle, out uint next);
            // It says where its pixels are, and those stay where they are.
            own.AddRange(details.Main.Where(entry => !own.Exists(other => other.Tag == entry.Tag)));
            own.RemoveAll(entry => entry.Tag is Exif or Place);
            using var file = new MemoryStream();
            file.Write(tiff);
            if (file.Length % 2 != 0)
                file.WriteByte(0);
            uint first = (uint)file.Length;
            WriteAll(file, own, details, next, start: 0, isLittle);
            var made = file.ToArray();
            Put(made.AsSpan(4), first, isLittle);
            return made;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidDataException)
        {
            return tiff;
        }
    }

    private static Details? Collect(byte[] tiff)
    {
        if (IsLittle(tiff) is not { } isLittle)
            return null;
        try
        {
            var main = Directory(tiff, Number(tiff.AsSpan(4), isLittle), isLittle, out _);
            // One that is broken is no reason to leave out the others.
            List<Entry> Below(ushort tag)
            {
                try { return main.Find(entry => entry.Tag == tag) is { Data.Length: 4 } link ? Directory(tiff, Number(link.Data, true), isLittle, out _) : []; }
                catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidDataException) { return []; }
            }

            return new([.. main.Where(entry => Kept.Contains(entry.Tag))], [.. Below(Exif).Where(entry => entry.Tag != 0xA005)], Below(Place));
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidDataException)
        {
            return null;
        }
    }

    private static bool? IsLittle(ReadOnlySpan<byte> tiff) => tiff.Length < 8 ? null : tiff.StartsWith("II*\0"u8) ? true : tiff.StartsWith("MM\0*"u8) ? false : null;

    private static List<Entry> Directory(byte[] tiff, uint place, bool isLittle, out uint next)
    {
        var from = tiff.AsSpan(checked((int)Math.Min(place, int.MaxValue)));
        int count = Short(from, isLittle);
        var entries = new List<Entry>(count);
        for (int i = 0; i < count; i++)
        {
            var line = from.Slice(2 + i * 12, 12);
            ushort type = Short(line[2..], isLittle);
            uint number = Number(line[4..], isLittle);
            if (type is 0 or > 12)
                continue;
            long length = (long)number * Sizes[type];
            if (length > tiff.Length)
                throw new InvalidDataException();
            var data = (length <= 4 ? line.Slice(8, (int)length) : tiff.AsSpan((int)Math.Min(Number(line[8..], isLittle), int.MaxValue), (int)length)).ToArray();
            entries.Add(new Entry(Short(line, isLittle), type, number, isLittle ? data : Turned(data, type)));
        }

        next = Number(from[(2 + count * 12)..], isLittle);
        return entries;
    }

    private static void WriteAll(MemoryStream file, List<Entry> main, Details details, uint next, int start, bool isLittle)
    {
        var (exif, place) = (details.Exif.Count > 0, details.Place.Count > 0);
        // First with links to nowhere, because only then it is known where the others begin.
        long begin = file.Position;
        List<Entry> With(uint one, uint other) => [.. main, .. exif ? [Link(Exif, one)] : Array.Empty<Entry>(), .. place ? [Link(Place, other)] : Array.Empty<Entry>()];
        Write(file, With(0, 0), next, start, isLittle);
        uint exifAt = (uint)(file.Position - start);
        if (exif)
            Write(file, details.Exif, 0, start, isLittle);
        uint placeAt = (uint)(file.Position - start);
        if (place)
            Write(file, details.Place, 0, start, isLittle);
        long end = file.Position;
        file.Position = begin;
        Write(file, With(exifAt, placeAt), next, start, isLittle);
        file.Position = end;
    }

    private static Entry Link(ushort tag, uint to)
    {
        var data = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(data, to);
        return new Entry(tag, 4, 1, data);
    }

    private static void Write(MemoryStream file, List<Entry> entries, uint next, int start, bool isLittle)
    {
        var lines = new byte[2 + entries.Count * 12 + 4];
        Put(lines, (ushort)entries.Count, isLittle);
        long after = file.Position - start + lines.Length;
        using var rest = new MemoryStream();
        int line = 2;
        foreach (var entry in entries.OrderBy(entry => entry.Tag))
        {
            Put(lines.AsSpan(line), entry.Tag, isLittle);
            Put(lines.AsSpan(line + 2), entry.Type, isLittle);
            Put(lines.AsSpan(line + 4), entry.Count, isLittle);
            var data = isLittle ? entry.Data : Turned(entry.Data, entry.Type);
            if (data.Length <= 4)
            {
                data.CopyTo(lines, line + 8);
            }
            else
            {
                Put(lines.AsSpan(line + 8), (uint)(after + rest.Length), isLittle);
                rest.Write(data);
                if (rest.Length % 2 != 0)
                    rest.WriteByte(0);
            }

            line += 12;
        }

        Put(lines.AsSpan(line), next, isLittle);
        file.Write(lines);
        rest.WriteTo(file);
    }

    /// <summary>The bytes of each number the other way around. Those with two parts have two numbers.</summary>
    private static byte[] Turned(byte[] data, ushort type)
    {
        int each = type is 5 or 10 ? 4 : Sizes[type];
        var turned = (byte[])data.Clone();
        for (int i = 0; each > 1 && i + each <= turned.Length; i += each)
            Array.Reverse(turned, i, each);
        return turned;
    }

    private static ushort Short(ReadOnlySpan<byte> from, bool isLittle) => isLittle ? BinaryPrimitives.ReadUInt16LittleEndian(from) : BinaryPrimitives.ReadUInt16BigEndian(from);
    private static uint Number(ReadOnlySpan<byte> from, bool isLittle) => isLittle ? BinaryPrimitives.ReadUInt32LittleEndian(from) : BinaryPrimitives.ReadUInt32BigEndian(from);

    private static void Put(Span<byte> to, ushort number, bool isLittle)
    {
        if (isLittle)
            BinaryPrimitives.WriteUInt16LittleEndian(to, number);
        else
            BinaryPrimitives.WriteUInt16BigEndian(to, number);
    }

    private static void Put(Span<byte> to, uint number, bool isLittle)
    {
        if (isLittle)
            BinaryPrimitives.WriteUInt32LittleEndian(to, number);
        else
            BinaryPrimitives.WriteUInt32BigEndian(to, number);
    }
}
