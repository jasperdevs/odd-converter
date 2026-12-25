using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ImageMagick;

namespace OddConverter.Engine;

/// <summary>Reads and writes pictures.</summary>
internal static class Images
{
    static Images()
    {
        // The files decide how large a picture is, so there has to be a limit to what they can ask for.
        ulong memory = (ulong)GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        ResourceLimits.Memory = Math.Max(1UL << 30, memory / 2);
        ResourceLimits.Disk = 8UL << 30;
        ResourceLimits.Width = ResourceLimits.Height = 100_000;
        // Several files are done at once, and each does not need all of the processor.
        ResourceLimits.Thread = (ulong)Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
    }

    /// <summary>About how many bytes it takes to convert a picture, for deciding how many to open at once.</summary>
    public static long MemoryFor(Source source, Format target)
    {
        const long unknown = 600L << 20;
        if (source.Format == Formats.Raw)
            return unknown * 2;
        try
        {
            using var file = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var pages = new MagickImageCollection();
            pages.Ping(file, new MagickReadSettings { Format = Coder(source) });
            // 8 bytes for each pixel of every page, and what is needed to write one of them.
            long Size(IMagickImage<ushort> page) => (long)page.Width * page.Height;
            return source.Size + pages.Sum(Size) * 8 + pages.Max(Size) * (target == Formats.Avif || target == Formats.Jxl ? 28 : 14);
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return unknown;
        }
    }

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (Conversion.FitsAlready(source, target, options))
            throw new NothingToDoException(NothingToDoException.FitsAlready);
        string folder = Conversion.FolderOf(source, options), name = options.NameFor(source);
        if (source.IsAnimated && (target == Formats.Gif || target == Formats.WebP))
            return ([ConvertMoving(source, target, options, stop)], null);

        using var pages = Read(source, options, all: source.Format == Formats.Tiff);
        progress(0.4);
        Message? note = Moves(source) ? OnlyFirst : null;
        if (pages.Count == 1)
        {
            stop.ThrowIfCancellationRequested();
            if (pages[0].HasAlpha && !HasTransparency(target) && !pages[0].IsOpaque)
                note ??= new("{0} can't be see-through, so the background is white now.", target.Name);
            var bytes = Encode(pages[0], target, options, stop);
            progress(0.9);
            if (source.Format == target && bytes.Length >= source.Size && options is { KeepsSize: true, RemoveLocation: false, RemoveDetails: false } && options.Edit == Edit.None)
                throw new NothingToDoException(NothingToDoException.AsSmallAsItGets);
            return ([Save(bytes, source, target, options, stop)], note);
        }

        using var all = new SafeFile(folder, "");
        string number = new('0', pages.Count.ToString(CultureInfo.InvariantCulture).Length);
        for (int i = 0; i < pages.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            File.WriteAllBytes(Path.Combine(all.Path, $"{name}-{(i + 1).ToString(number, CultureInfo.InvariantCulture)}{target.Extension}"), Encode(pages[i], target, options, stop));
            progress(0.4 + 0.5 * (i + 1) / pages.Count);
        }

        string kept = all.Keep(source, options, "", stop);
        return ([.. Directory.GetFiles(kept).Order(StringComparer.Ordinal)], new("{0} pages, in a folder.", pages.Count));
    }

    internal static readonly Message OnlyFirst = new("Only the first picture of the animation is in the result.") { IsLoss = true };

    /// <summary>Whether there are more pictures than the first. For AVIF and JPEG XL, only looking further inside tells.</summary>
    internal static bool Moves(Source source)
    {
        if (source.IsAnimated || source.Format != Formats.Avif && source.Format != Formats.Jxl)
            return source.IsAnimated;
        using var pictures = new MagickImageCollection();
        pictures.Ping(ReadFile(source.Path), new MagickReadSettings { Format = Coder(source) });
        return pictures.Count > 1;
    }

    /// <summary>
    /// A JPG that ends too early still opens, and is grey from there on. The picture library only warns about that, as it does
    /// about strange bytes between two parts or a missing end mark, which many good photos have.
    /// </summary>
    internal static bool IsDamage(MagickException warning) =>
        warning.Message.Contains("premature end of data", StringComparison.OrdinalIgnoreCase) || warning.Message.Contains("bad Huffman code", StringComparison.OrdinalIgnoreCase)
        || warning.RelatedExceptions.Any(IsDamage);

    /// <summary>What does not get smaller has to be small enough already.</summary>
    internal static void CheckSize(long size, Options options)
    {
        if (size > options.MaxBytes)
            throw new ConversionException(new("It would be {0}, and it can't get smaller.", ByteSize.Show(size)));
    }

    internal static string Save(byte[] bytes, Source source, Format target, Options options, CancellationToken stop = default)
    {
        CheckSize(bytes.Length, options);
        using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
        try
        {
            File.WriteAllBytes(file.Path, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConversionException(Problems.Explain(ex), ex);
        }

        return file.Keep(source, options, target.Extension, stop);
    }

    /// <summary>Upright, in the right size, and with only the details that should stay.</summary>
    /// <param name="all">Every page, instead of only the first.</param>
    internal static MagickImageCollection Read(Source source, Options options, bool all)
    {
        byte[] file = ReadFile(source.Path);
        var settings = new MagickReadSettings { Format = Coder(source), BackgroundColor = MagickColors.Transparent };
        if (!all && source.Format != Formats.Ico)
        {
            settings.FrameIndex = 0;
            settings.FrameCount = 1;
        }

        var pages = new MagickImageCollection();
        bool isDamaged = false;
        pages.Warning += (_, warning) => isDamaged |= IsDamage(warning.Exception);
        try
        {
            if (source.Format == Formats.Svg)
                ReadDrawing(pages, file, settings, options);
            else
                pages.Read(file, settings);
            if (pages.Count == 0 || isDamaged)
                throw new ConversionException(Problems.Damaged);
            if (source.Format == Formats.Ico)
                KeepLargest(pages);
            if (source.Format == Formats.Tiff && TiffDetails.Read(file) is { } details)
                pages[0].SetProfile(new ExifProfile(details));
            foreach (var page in pages)
                Prepare(page, source.Format, options);
            return pages;
        }
        catch
        {
            pages.Dispose();
            throw;
        }
    }

    /// <summary>When the camera says that a photo was taken.</summary>
    internal static string? TakenOn(Source source)
    {
        try
        {
            using var file = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var picture = new MagickImage();
            picture.Ping(file, new MagickReadSettings { Format = Coder(source) });
            return picture.GetExifProfile()?.GetValue(ExifTag.DateTimeOriginal)?.Value;
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static byte[] ReadFile(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > int.MaxValue - 100)
                throw new ConversionException("The picture is too large for this computer.");
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConversionException(Problems.Explain(ex), ex);
        }
    }

    /// <summary>The name decides nothing: a file that says it is a script for the picture library must not be run as one.</summary>
    private static MagickFormat Coder(Source source) => source.Format.Id switch
    {
        "jpg" => MagickFormat.Jpeg,
        "png" => MagickFormat.Png,
        "webp" => MagickFormat.WebP,
        "avif" => MagickFormat.Avif,
        "jxl" => MagickFormat.Jxl,
        "gif" => MagickFormat.Gif,
        "tiff" => MagickFormat.Tiff,
        "bmp" => MagickFormat.Bmp,
        "ico" => MagickFormat.Ico,
        "heic" => MagickFormat.Heic,
        "svg" => MagickFormat.Svg,
        "psd" => MagickFormat.Psd,
        "tga" => MagickFormat.Tga,
        "jp2" => MagickFormat.Jp2,
        "qoi" => MagickFormat.Qoi,
        "dds" => MagickFormat.Dds,
        _ => Enum.TryParse(Path.GetExtension(source.Path).TrimStart('.') is "3fr" or "3FR" ? "ThreeFr" : Path.GetExtension(source.Path).TrimStart('.'), ignoreCase: true, out MagickFormat raw) ? raw : MagickFormat.Dng,
    };

    /// <summary>A drawing has no pixels, so it is drawn as large as it should become. Small icons get at least 1024.</summary>
    private static void ReadDrawing(MagickImageCollection pages, byte[] file, MagickReadSettings settings, Options options)
    {
        if (file.Length > 2 && file[0] == 0x1F && file[1] == 0x8B)
        {
            using var packed = new System.IO.Compression.GZipStream(new MemoryStream(file), System.IO.Compression.CompressionMode.Decompress);
            using var unpacked = new MemoryStream();
            packed.CopyTo(unpacked);
            file = unpacked.ToArray();
        }

        settings.Density = new Density(96);
        using (var measured = new MagickImage())
        {
            measured.Ping(file, settings);
            double side = Math.Max(measured.Width, measured.Height), size = options.SideFor(side) ?? Math.Max(1024, side);
            settings.Density = new Density(Math.Clamp(96 * size / Math.Max(1, side), 1, 96 * 200));
        }

        pages.Read(file, settings);
    }

    private static void KeepLargest(MagickImageCollection pages)
    {
        var largest = pages.OrderByDescending(page => page.Width * page.Height).ThenByDescending(page => page.Depth).First();
        foreach (var other in pages.Where(page => !ReferenceEquals(page, largest)).ToList())
        {
            pages.Remove(other);
            other.Dispose();
        }
    }

    private static void Prepare(IMagickImage<ushort> page, Format from, Options options)
    {
        // libheif has turned HEIC and AVIF already, and leaves the note about it in the file.
        if (from != Formats.Heic && from != Formats.Avif && from != Formats.Raw)
            page.AutoOrient();
        page.Orientation = Orientation.TopLeft;
        if (page.GetExifProfile() is { } exif && exif.GetValue(ExifTag.Orientation) is not null)
        {
            exif.SetValue(ExifTag.Orientation, (ushort)1);
            page.SetProfile(exif);
        }

        page.ResetPage();
        // Print colors look wrong in nearly every program that is not made for printing.
        if (page.ColorSpace == ColorSpace.CMYK)
        {
            if (page.GetColorProfile() is null)
                page.ColorSpace = ColorSpace.sRGB;
            else
                page.TransformColorSpace(ColorProfiles.SRGB);
        }

        Change(page, options.Edit);
        if (from != Formats.Svg && options.SideFor(Math.Max(page.Width, page.Height)) is { } side && Math.Max(page.Width, page.Height) > side)
            page.Resize(new MagickGeometry((uint)side, (uint)side) { IgnoreAspectRatio = false, Greater = true });

        if (options.RemoveDetails)
        {
            // Without its color profile a photo has other colors, so that stays.
            foreach (var name in page.ProfileNames.Where(name => name is not ("icc" or "icm")).ToList())
                page.RemoveProfile(name);
            foreach (var attribute in page.AttributeNames.Where(name => !name.StartsWith("icc:", StringComparison.Ordinal)).ToList())
                page.RemoveAttribute(attribute);
            page.Comment = null;
        }
        else if (options.RemoveLocation)
        {
            RemoveLocation(page);
        }
    }

    /// <summary>Turned, mirrored and cut.</summary>
    internal static void Change(IMagickImage<ushort> page, Edit edit)
    {
        if (edit.Turn != 0)
            page.Rotate(edit.Turn);
        if (edit.Mirror)
            page.Flop();
        if (edit.Crop is { } crop)
        {
            var (x, y, width, height) = crop.Of((int)page.Width, (int)page.Height);
            page.Crop(new MagickGeometry(x, y, (uint)width, (uint)height));
        }

        if (edit.ChangesPicture)
            page.ResetPage();
    }

    internal static void RemoveLocation(IMagickImage<ushort> page)
    {
        if (page.GetExifProfile() is { } exif)
        {
            foreach (var value in exif.Values.Where(value => value.Tag.ToString()!.StartsWith("GPS", StringComparison.Ordinal)).ToList())
                exif.RemoveValue(value.Tag);
            // One with nothing left in it can't be set, and then the old one would stay.
            page.RemoveProfile("exif");
            if (exif.Values.Any())
                page.SetProfile(exif);
        }

        if (page.GetXmpProfile() is { } xmp)
        {
            page.RemoveProfile("xmp");
            if (WithoutLocation(xmp.ToByteArray()) is { } clean)
                page.SetProfile(new XmpProfile(clean));
        }

        page.RemoveProfile("iptc"); // names of cities and countries
        foreach (var name in page.AttributeNames.Where(name => name.StartsWith("exif:GPS", StringComparison.OrdinalIgnoreCase)).ToList())
            page.RemoveAttribute(name);
    }

    private static readonly string[] Places = ["City", "State", "Country", "Location", "CountryCode", "LocationCreated", "LocationShown", "Sublocation"];

    internal static byte[]? WithoutLocation(byte[] xmp)
    {
        try
        {
            string text = Encoding.UTF8.GetString(xmp).Trim('\0', '\uFEFF', ' ', '\r', '\n');
            var document = XDocument.Parse(text);
            static bool Tells(XName name) => name.LocalName.StartsWith("GPS", StringComparison.Ordinal) || Places.Contains(name.LocalName);
            document.Descendants().Attributes().Where(attribute => Tells(attribute.Name)).ToList().ForEach(attribute => attribute.Remove());
            document.Descendants().Where(element => Tells(element.Name)).ToList().ForEach(element => element.Remove());
            return Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
        }
        catch (System.Xml.XmlException)
        {
            return null; // rather none of it than a place that was missed
        }
    }

    internal static bool HasTransparency(Format format) => format != Formats.Jpg && format != Formats.Bmp && format != Formats.Pdf;

    /// <summary>A picture as a file of this format, as small as was asked.</summary>
    internal static byte[] Encode(IMagickImage<ushort> picture, Format target, Options options, CancellationToken stop)
    {
        if (picture.HasAlpha && !HasTransparency(target))
        {
            picture.BackgroundColor = MagickColors.White;
            picture.Alpha(AlphaAction.Remove);
            picture.Alpha(AlphaAction.Off);
        }

        if ((target == Formats.WebP ? 16_383 : target == Formats.Jpg ? 65_535 : (int?)null) is { } side && Math.Max(picture.Width, picture.Height) > side)
            throw new ConversionException(new("{0} can't hold pictures with more than {1} pixels on a side.", target.Name, side));
        // These have no place for a color profile, so the colors have to be the usual ones.
        if ((target == Formats.Gif || target == Formats.Bmp || target == Formats.Ico) && picture.GetColorProfile() is not null)
            picture.TransformColorSpace(ColorProfiles.SRGB);
        if (target == Formats.Ico)
        {
            // Without the largest pictures, an icon is still an icon.
            foreach (uint most in (uint[])[256, 128, 64, 48, 32, 24, 16])
                if (EncodeIcon(picture, most) is var icon && (options.MaxBytes is not { } room || icon.Length <= room))
                    return icon;
            throw new ConversionException(Problems.TooSmall);
        }

        int quality = options.ExactQuality is { } exact ? Math.Clamp(exact, 1, 100) : target.Id switch
        {
            "avif" => options.Pick(45, 63, 80),
            "jxl" => options.Pick(70, 88, 96),
            "webp" => options.Pick(70, 86, 95),
            _ => options.Pick(72, 90, 96),
        };
        var file = Write(picture, target, quality);
        if (options.MaxBytes is not { } limit || file.Length <= limit)
            return file;

        bool hasQuality = target == Formats.Jpg || target == Formats.WebP || target == Formats.Avif || target == Formats.Jxl;
        // First less quality, down to where it starts to show. Then fewer pixels, which looks better than less quality still.
        double scale = 1;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            stop.ThrowIfCancellationRequested();
            using var smaller = scale < 1 ? picture.Clone() : null;
            smaller?.Resize(new Percentage(scale * 100));
            var now = smaller ?? picture;
            if (hasQuality)
            {
                int low = target == Formats.Avif ? 30 : 50, high = quality;
                byte[]? best = null;
                file = Write(now, target, low);
                if (file.Length <= limit)
                {
                    best = file;
                    while (high - low > 3)
                    {
                        stop.ThrowIfCancellationRequested();
                        int middle = (low + high) / 2;
                        var candidate = Write(now, target, middle);
                        if (candidate.Length <= limit)
                            (best, low) = (candidate, middle);
                        else
                            high = middle;
                    }

                    return best;
                }
            }
            else
            {
                file = scale < 1 ? Write(now, target, quality) : file;
                if (file.Length <= limit)
                    return file;
            }

            scale *= Math.Clamp(Math.Sqrt((double)limit / file.Length) * 0.97, 0.3, 0.92);
            if (Math.Max(picture.Width, picture.Height) * scale < 16)
                break;
        }

        throw new ConversionException(Problems.TooSmall);
    }

    /// <summary>From a camera, by the kind of file it was. Drawings and screenshots are something else for a format that packs them.</summary>
    private static bool IsPhoto(IMagickImage<ushort> picture) => picture.Format is MagickFormat.Jpeg or MagickFormat.Heic or MagickFormat.Dng || picture.GetExifProfile()?.GetValue(ExifTag.Make) is not null;

    /// <summary>JPEG XL knows these by itself. With others, not everything that reads it gets the colors right.</summary>
    private static bool HasKnownColors(IMagickImage<ushort> picture) =>
        picture.ColorSpace == ColorSpace.Gray || picture.GetColorProfile() is not { } profile || new[] { "sRGB", "Display P3", "Adobe RGB" }.Any(name => profile.Description?.Contains(name, StringComparison.OrdinalIgnoreCase) == true);

    private static byte[] Write(IMagickImage<ushort> picture, Format target, int quality)
    {
        picture.Quality = (uint)quality;
        switch (target.Id)
        {
            case "jpg":
                picture.Settings.Interlace = Interlace.Jpeg;
                // Full color for red text and thin lines. Below that quality nobody sees the difference.
                picture.Settings.SetDefine(MagickFormat.Jpeg, "sampling-factor", quality >= 88 ? "4:4:4" : "4:2:0");
                return picture.ToByteArray(MagickFormat.Jpeg);
            case "png":
                // How hard it tries, not how it looks. On a photo, the last 4 % take five times as long.
                picture.Quality = IsPhoto(picture) ? 35u : 75;
                return picture.ToByteArray(MagickFormat.Png);
            case "webp":
                picture.Settings.SetDefine(MagickFormat.WebP, "lossless", quality == 100);
                picture.Settings.SetDefine(MagickFormat.WebP, "method", "4");
                return picture.ToByteArray(MagickFormat.WebP);
            case "avif":
                picture.Settings.SetDefine(MagickFormat.Heic, "speed", "6");
                return picture.ToByteArray(MagickFormat.Avif);
            case "jxl":
#if MAGICK14
                // This version forgets the profile, so the colors have to be the usual ones.
                if (quality < 100 && picture.ColorSpace != ColorSpace.Gray && picture.GetColorProfile() is not null)
                    picture.TransformColorSpace(ColorProfiles.SRGB);
#else
                if (quality < 100 && !HasKnownColors(picture))
                    picture.TransformColorSpace(ColorProfiles.AdobeRGB1998);
#endif
                picture.Settings.SetDefine(MagickFormat.Jxl, "effort", IsPhoto(picture) && quality < 100 ? "4" : "5");
                return picture.ToByteArray(MagickFormat.Jxl);
            case "tiff":
                picture.Settings.Compression = CompressionMethod.Zip;
                var tiff = picture.ToByteArray(MagickFormat.Tiff);
                return picture.GetExifProfile()?.ToByteArray() is { } details ? TiffDetails.Add(tiff, details) : tiff;
            case "bmp":
                return picture.ToByteArray(MagickFormat.Bmp3);
            case "gif":
                return picture.ToByteArray(MagickFormat.Gif);
            default:
                throw new ConversionException(Problems.Unknown);
        }
    }

    /// <summary>All sizes that Windows asks for, square, with see-through edges.</summary>
    private static byte[] EncodeIcon(IMagickImage<ushort> picture, uint most)
    {
        var sizes = new List<(uint Size, byte[] File)>();
        uint largest = Math.Min(most, Math.Max(picture.Width, picture.Height));
        foreach (uint size in (uint[])[256, 128, 64, 48, 32, 24, 16])
        {
            if (size > largest && size != 16)
                continue;
            var icon = picture.Clone();
            icon.Resize(new MagickGeometry(size, size));
            icon.BackgroundColor = MagickColors.Transparent;
            icon.Alpha(AlphaAction.Set);
            icon.Extent(size, size, Gravity.Center, MagickColors.Transparent);
            foreach (var profile in icon.ProfileNames.ToList())
                icon.RemoveProfile(profile);
            // Large ones as a PNG, which makes the file a tenth as large. Small ones the old way, which everything can read.
            sizes.Add((size, size >= 64 ? icon.ToByteArray(MagickFormat.Png32) : icon.ToByteArray(MagickFormat.Ico)[22..]));
            icon.Dispose();
        }

        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write([0, 0, 1, 0]);
        writer.Write((ushort)sizes.Count);
        int place = 6 + 16 * sizes.Count;
        foreach (var (size, data) in sizes)
        {
            writer.Write([(byte)size, (byte)size, 0, 0, 1, 0, 32, 0]); // 256 is written as 0
            writer.Write(data.Length);
            writer.Write(place);
            place += data.Length;
        }

        foreach (var (_, data) in sizes)
            writer.Write(data);
        return file.ToArray();
    }

    private static string ConvertMoving(Source source, Format target, Options options, CancellationToken stop)
    {
        using var frames = ReadFrames(source, options);
        byte[]? file = null;
        // An animation gets smaller with fewer pixels first, then with less quality.
        for (int attempt = 0; attempt < 8; attempt++)
        {
            stop.ThrowIfCancellationRequested();
            using var copy = target == Formats.Gif ? Colored(frames) : new MagickImageCollection(frames.Select(frame => frame.Clone()));
            foreach (var frame in copy)
            {
                frame.Quality = (uint)(options.ExactQuality ?? options.Pick(60, 80, 92));
                if (target == Formats.WebP)
                    frame.Settings.SetDefine(MagickFormat.WebP, "method", "3");
            }

            file = copy.ToByteArray(target == Formats.Gif ? MagickFormat.Gif : MagickFormat.WebP);
            if (options.MaxBytes is not { } limit || file.Length <= limit)
            {
                if (source.Format == target && file.Length >= source.Size && options.KeepsSize && options.Edit == Edit.None)
                    throw new NothingToDoException(NothingToDoException.AsSmallAsItGets);
                return Save(file, source, target, options, stop);
            }

            double scale = Math.Clamp(Math.Sqrt((double)limit / file.Length) * 0.95, 0.3, 0.9);
            if (Math.Max(frames[0].Width, frames[0].Height) * scale < 32)
                break;
            foreach (var frame in frames)
                frame.Resize(new Percentage(scale * 100));
        }

        throw new ConversionException(Problems.TooSmall);
    }

    /// <summary>GIF has 256 colors, and a pixel is see-through or not.</summary>
    private static MagickImageCollection Colored(MagickImageCollection frames)
    {
        var copy = new MagickImageCollection(frames.Select(frame => frame.Clone()));
        foreach (var frame in copy)
        {
            if (frame.HasAlpha)
                frame.Threshold(new Percentage(50), Channels.Alpha);
            frame.GifDisposeMethod = GifDisposeMethod.Background;
            frame.Quantize(new QuantizeSettings { Colors = 255, DitherMethod = DitherMethod.FloydSteinberg });
        }

        if (copy.All(frame => !frame.HasAlpha || frame.IsOpaque))
            copy.OptimizePlus();
        return copy;
    }

    /// <summary>Every picture of an animation, whole and in the same size, with how long it is shown.</summary>
    internal static MagickImageCollection ReadFrames(Source source, Options options)
    {
        var frames = new MagickImageCollection();
        bool isDamaged = false;
        frames.Warning += (_, warning) => isDamaged |= IsDamage(warning.Exception);
        try
        {
            frames.Read(ReadFile(source.Path), new MagickReadSettings { Format = Coder(source), BackgroundColor = MagickColors.Transparent });
            if (isDamaged)
                throw new ConversionException(Problems.Damaged);
            frames.Coalesce();
            foreach (var frame in frames)
            {
                Change(frame, options.Edit);
                if (options.SideFor(Math.Max(frame.Width, frame.Height)) is { } side && Math.Max(frame.Width, frame.Height) > side)
                    frame.Resize(new MagickGeometry((uint)side, (uint)side) { Greater = true });
                if (options.RemoveDetails)
                    frame.Strip();
                else if (options.RemoveLocation)
                    RemoveLocation(frame);
            }

            return frames;
        }
        catch
        {
            frames.Dispose();
            throw;
        }
    }
}
