using System.Buffers.Binary;
using System.Text;

namespace OddConverter.Engine;

/// <summary>A file that someone wants to convert, and what it really is.</summary>
/// <param name="IsAnimated">A GIF, WebP or PNG with more than one picture.</param>
/// <param name="IsList">A JSON file with a list, which can become a table.</param>
public sealed record Source(string Path, Format Format, long Size, bool IsAnimated = false, bool IsList = false)
{
    /// <summary>An MKV or WebM with subtitles that are text.</summary>
    public bool HasTexts { get; init; }

    /// <summary>The folder that was dropped, if it was one. Results in another folder keep the folders below it.</summary>
    public string? Root { get; init; }

    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Looks at the beginning of a file. What is in it counts more than its name: photos called .jpg are often HEIC.</summary>
    /// <exception cref="ConversionException">It can't be read, or is of no kind OddConverter knows.</exception>
    public static Source Open(string path, string? root = null)
    {
        path = System.IO.Path.GetFullPath(path);
        var head = new byte[4096];
        long size;
        int read;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            size = file.Length;
            read = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConversionException(Problems.Explain(ex), ex);
        }

        if (read == 0)
            throw new ConversionException(Problems.Empty);
        var start = head.AsSpan(0, read);
        var format = Recognize(start, System.IO.Path.GetExtension(path)) ?? throw new ConversionException(Problems.Unknown);
        return new Source(path, format, size, IsMoving(format, start, path), format == Formats.Json && StartsList(start)) { Root = root, HasTexts = (format == Formats.Mkv || format == Formats.WebM) && ListsTexts(path) };
    }

    /// <summary>The list of what is in an MKV is near its beginning.</summary>
    private static bool ListsTexts(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var beginning = new byte[256 << 10];
            return beginning.AsSpan(0, file.ReadAtLeast(beginning, beginning.Length, throwOnEndOfStream: false)).IndexOf("S_TEXT/"u8) >= 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>All files in there that can be converted, also from folders below. Hidden ones and links are left out.</summary>
    /// <param name="left">Called for a file that can't be used. In a folder, files of other kinds are none of anyone's business.</param>
    public static IEnumerable<Source> Find(IEnumerable<string> paths, Action<string, Message>? left = null, bool below = true, CancellationToken stop = default, Action<string, IReadOnlyList<string>>? others = null)
    {
        var seen = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            stop.ThrowIfCancellationRequested();
            if (path.Length == 0 || path.Contains('\0', StringComparison.Ordinal))
            {
                left?.Invoke(path, Problems.Missing);
            }
            else if (Directory.Exists(path))
            {
                var root = System.IO.Path.GetFullPath(path);
                var files = Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = below, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint });
                var unknown = new List<string>();
                // What is in a folder comes before what is in the folders inside it.
                foreach (var file in files.OrderBy(System.IO.Path.GetDirectoryName, NaturalOrder.Default).ThenBy(System.IO.Path.GetFileName, NaturalOrder.Default))
                {
                    stop.ThrowIfCancellationRequested();
                    // Macs leave a small file like this beside each photo on a USB stick.
                    if (System.IO.Path.GetFileName(file).StartsWith("._", StringComparison.Ordinal) || !seen.Add(file))
                        continue;
                    if (Formats.Find(System.IO.Path.GetExtension(file)) is not { } likely || Formats.Text == likely || Formats.Html == likely)
                        unknown.Add(System.IO.Path.GetFileName(file));
                    else if (Try(file, root, (name, reason) => { if (reason == Problems.Unknown) unknown.Add(System.IO.Path.GetFileName(name)); else left?.Invoke(name, reason); }) is { } found)
                        yield return found;
                }

                if (unknown.Count > 0)
                    others?.Invoke(root, unknown);
            }
            else if (seen.Add(System.IO.Path.GetFullPath(path)) && Try(path, null, left) is { } single)
            {
                yield return single;
            }
        }
    }

    private static Source? Try(string path, string? root, Action<string, Message>? left)
    {
        try
        {
            var source = Open(path, root);
            if (Formats.TargetsOf(source).Count > 0)
                return source;
            left?.Invoke(path, Problems.Unknown);
        }
        catch (ConversionException ex)
        {
            left?.Invoke(path, ex.Reason);
        }

        return null;
    }

    internal static Format? Recognize(ReadOnlySpan<byte> head, string extension)
    {
        var named = Formats.Find(extension);
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return Formats.Jpg;
        if (head.StartsWith("\x89PNG"u8) || head.Length > 4 && head[0] == 0x89 && head[1..4].SequenceEqual("PNG"u8)) return Formats.Png;
        if (head.StartsWith("GIF8"u8)) return Formats.Gif;
        if (head.StartsWith("%PDF-"u8)) return Formats.Pdf;
        if (head.StartsWith("{\\rtf"u8)) return Formats.Rtf;
        if (head.StartsWith("8BPS"u8)) return Formats.Psd;
        if (head.StartsWith("qoif"u8)) return Formats.Qoi;
        if (head.StartsWith("DDS "u8)) return Formats.Dds;
        if (head.StartsWith("fLaC"u8)) return Formats.Flac;
        if (head.StartsWith("ID3"u8)) return named is { Kind: Kind.Sound } ? named : Formats.Mp3;
        if (head.StartsWith("#!AMR"u8)) return Formats.Amr;
        if (head.StartsWith("caff"u8)) return Formats.Caf;
        if (head.StartsWith("wvpk"u8)) return Formats.WavPack;
        if (head.StartsWith("MAC "u8)) return Formats.Ape;
        if (head.StartsWith("FLV"u8)) return Formats.Flv;
        if (head.StartsWith("FUJIFILMCCD-RAW"u8)) return Formats.Raw;
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x0A]) || head.StartsWith((ReadOnlySpan<byte>)[0, 0, 0, 0xC, (byte)'J', (byte)'X', (byte)'L', (byte)' '])) return Formats.Jxl;
        if (head.StartsWith((ReadOnlySpan<byte>)[0, 0, 0, 0xC, (byte)'j', (byte)'P', (byte)' ', (byte)' ']) || head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0x4F, 0xFF, 0x51])) return Formats.Jp2;
        if (head.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11])) return named == Formats.Wma ? Formats.Wma : Formats.Wmv;
        if (head.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3]))
            return named == Formats.Mka ? named : head[..Math.Min(64, head.Length)].IndexOf("webm"u8) > 0 ? Formats.WebM : Formats.Mkv;
        if (head.Length >= 12 && head.StartsWith("RIFF"u8) || head.StartsWith("RF64"u8))
            return head.Length < 12 ? named : head[8..12] is var riff && riff.SequenceEqual("WEBP"u8) ? Formats.WebP : riff.SequenceEqual("AVI "u8) ? Formats.Avi : riff.SequenceEqual("WAVE"u8) ? Formats.Wav : named;
        if (head.Length >= 12 && head.StartsWith("FORM"u8) && head[8..11].SequenceEqual("AIF"u8)) return Formats.Aiff;
        if (head.StartsWith("OggS"u8))
            return head.IndexOf("OpusHead"u8) >= 0 ? Formats.Opus : head.IndexOf("theora"u8) >= 0 ? Formats.Ogv : Formats.Ogg;
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
            return Brand(head, named);
        if (head.Length >= 8 && (head[4..8].SequenceEqual("moov"u8) || head[4..8].SequenceEqual("mdat"u8) || head[4..8].SequenceEqual("wide"u8) || head[4..8].SequenceEqual("free"u8)))
            return named is { Kind: Kind.Video or Kind.Sound } ? named : Formats.Mov;
        if (head.StartsWith("II*\0"u8) || head.StartsWith("MM\0*"u8) || head.StartsWith("II+\0"u8) || head.StartsWith("MM\0+"u8) || head.StartsWith("IIRO"u8) || head.StartsWith("IIU\0"u8))
            return named == Formats.Raw ? Formats.Raw : Formats.Tiff; // most RAW files are a TIFF inside
        if (head.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0])) return named == Formats.Xls || named == Formats.Doc || named == Formats.Ppt ? named : null;
        if (head.StartsWith("PK\x03\x04"u8)) return named == Formats.Xlsx || named == Formats.Xls || named == Formats.Docx || named == Formats.Odt || named == Formats.Epub || named == Formats.Pptx || named == Formats.Odp ? named : null;
        if (head.StartsWith((ReadOnlySpan<byte>)[0, 0, 1, 0]) && named == Formats.Ico) return Formats.Ico;
        if (head.StartsWith("BM"u8) && named == Formats.Bmp) return Formats.Bmp;
        if (head.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]) && named == Formats.Svg) return Formats.Svg;
        if (named is null)
            return LooksLikeSvg(head) ? Formats.Svg : null;
        // These have a beginning that is always the same. Without it, the name is wrong.
        if (named == Formats.Jpg || named == Formats.Png || named == Formats.Gif || named == Formats.WebP || named == Formats.Avif || named == Formats.Heic || named == Formats.Pdf || named == Formats.Psd
            || named == Formats.Tiff || named == Formats.Bmp || named == Formats.Ico || named == Formats.Jxl || named == Formats.Xlsx || named == Formats.Xls || named == Formats.Docx || named == Formats.Doc || named == Formats.Odt || named == Formats.Rtf || named == Formats.Epub || named == Formats.Pptx || named == Formats.Ppt || named == Formats.Odp || named == Formats.Qoi || named == Formats.Dds || named == Formats.Jp2
            || named == Formats.Mkv || named == Formats.WebM || named == Formats.Flac)
            throw new ConversionException(Problems.Damaged);
        if (named == Formats.Svg && !LooksLikeSvg(head))
            throw new ConversionException(Problems.Damaged);
        // Text files, and media whose beginning is not always the same: FFmpeg finds out.
        bool isText = named.Kind is Kind.Table or Kind.Data or Kind.Subtitles or Kind.Document;
        if (isText && head.IndexOf((byte)0) >= 0 && Texts.TwoBytes(head) is null)
            throw new ConversionException(Problems.Damaged);
        if (named == Formats.Ts && !LooksLikeTs(head))
            return null; // TypeScript, most likely
        return named;
    }

    /// <summary>A video like this has the same byte at the beginning of every packet.</summary>
    private static bool LooksLikeTs(ReadOnlySpan<byte> head)
    {
        foreach (int packet in (int[])[188, 192, 204])
            for (int i = 0; i < packet && i + 2 * packet < head.Length; i++)
                if (head[i] == 0x47 && head[i + packet] == 0x47 && head[i + 2 * packet] == 0x47)
                    return true;
        return false;
    }

    private static Format Brand(ReadOnlySpan<byte> head, Format? named)
    {
        int length = Math.Clamp((int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(head), 256), 12, head.Length);
        string main = Encoding.Latin1.GetString(head[8..12]);
        string all = Encoding.Latin1.GetString(head[8..length]);
        return main switch
        {
            "avif" or "avis" => Formats.Avif,
            "heic" or "heix" or "heim" or "heis" or "hevc" or "hevx" => Formats.Heic,
            "mif1" or "msf1" => all.Contains("avif") ? Formats.Avif : Formats.Heic,
            "crx " => Formats.Raw,
            "qt  " => Formats.Mov,
            "M4A " or "M4B " or "M4P " => Formats.M4a,
            _ when main.StartsWith("3g", StringComparison.Ordinal) => named is { Kind: Kind.Sound } ? named : Formats.ThreeGp,
            _ => named is { Kind: Kind.Video or Kind.Sound } ? named : Formats.Mp4,
        };
    }

    private static bool LooksLikeSvg(ReadOnlySpan<byte> head)
    {
        string text = head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? Encoding.Unicode.GetString(head) : Encoding.UTF8.GetString(head);
        return text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('<') && text.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsList(ReadOnlySpan<byte> head) => (Texts.TwoBytes(head) ?? Encoding.UTF8).GetString(head).TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith('[');

    private static bool IsMoving(Format format, ReadOnlySpan<byte> head, string path)
    {
        if (format == Formats.Png)
            return head.IndexOf("acTL"u8) is var control and > 0 && (head.IndexOf("IDAT"u8) is var data && data < 0 || control < data);
        if (format == Formats.WebP)
            return head.Length > 21 && head[12..16].SequenceEqual("VP8X"u8) && (head[20] & 2) != 0;
        return format == Formats.Gif && CountsMoreThanOne(path);
    }

    /// <summary>Walks through the blocks of a GIF until the second picture.</summary>
    private static bool CountsMoreThanOne(string path)
    {
        try
        {
            using var file = new BufferedStream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), 1 << 16);
            var screen = new byte[13];
            file.ReadExactly(screen);
            if ((screen[10] & 0x80) != 0)
                file.Seek(3L << ((screen[10] & 7) + 1), SeekOrigin.Current);
            for (int pictures = 0; ;)
            {
                switch (file.ReadByte())
                {
                    case 0x21:
                        file.ReadByte();
                        break;
                    case 0x2C:
                        if (++pictures == 2)
                            return true;
                        var place = new byte[9];
                        file.ReadExactly(place);
                        if ((place[8] & 0x80) != 0)
                            file.Seek(3L << ((place[8] & 7) + 1), SeekOrigin.Current);
                        file.ReadByte();
                        break;
                    default:
                        return false;
                }

                for (int length; (length = file.ReadByte()) > 0;)
                    file.Seek(length, SeekOrigin.Current);
            }
        }
        catch (IOException)
        {
            return false;
        }
    }
}
