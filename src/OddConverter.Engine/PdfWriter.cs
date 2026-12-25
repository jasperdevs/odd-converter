using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ImageMagick;

namespace OddConverter.Engine;

/// <summary>Makes a PDF with a picture on each page. Photos are put in as they are, so they lose nothing.</summary>
internal static class PdfWriter
{
    public static (string[] Files, Message? Note) One(Source source, Options options, CancellationToken stop)
    {
        using var file = new SafeFile(Conversion.FolderOf(source, options), ".pdf");
        using (var pdf = new Pdf(file.Path))
        {
            foreach (var page in Prepare(source, options, options.MaxBytes, stop))
                pdf.Add(page);
            pdf.End();
        }

        CheckSize(file.Path, options);
        return ([file.Keep(source, options, ".pdf", stop)], Images.Moves(source) ? Images.OnlyFirst : null);
    }

    /// <summary>One PDF of all of them, in their order. A picture that can't be read is left out, and said so.</summary>
    public static void Join(IReadOnlyList<Job> jobs, Action<Job> start, Action<Job, Exception> failed, Action<Job, string[], Message?> done, CancellationToken stop)
    {
        if (jobs.Any(job => job.Source.Format == Formats.Pdf))
        {
            JoinAll(jobs, start, failed, done, stop);
            return;
        }

        var options = jobs[0].Options;
        var (folder, name) = PlaceFor(jobs);
        using var file = new SafeFile(folder, ".pdf");
        var pages = new List<(Job Job, int Page)>();
        using (var pdf = new Pdf(file.Path))
        {
            foreach (var job in jobs)
            {
                stop.ThrowIfCancellationRequested();
                start(job);
                try
                {
                    int page = pdf.Pages + 1;
                    foreach (var one in Prepare(job.Source, job.Options, options.MaxBytes / jobs.Count, stop))
                        pdf.Add(one);
                    pages.Add((job, page));
                }
                catch (Exception ex) when (ex is ConversionException or MagickException)
                {
                    failed(job, ex);
                }
            }

            if (pages.Count == 0)
                return;
            pdf.End();
        }

        CheckSize(file.Path, options);
        string kept = file.Keep(name, ".pdf", stop: stop, replace: options.Replace);
        foreach (var (job, page) in pages)
            done(job, [kept], jobs.Count == 1 ? null : new Message("Page {0}", page));
    }

    /// <summary>PDFs behind each other, with pictures between them if there are any.</summary>
    private static void JoinAll(IReadOnlyList<Job> jobs, Action<Job> start, Action<Job, Exception> failed, Action<Job, string[], Message?> done, CancellationToken stop)
    {
        var options = jobs[0].Options;
        using var work = new TemporaryFolder();
        var parts = new List<(Job Job, string Path)>();
        foreach (var job in jobs)
        {
            stop.ThrowIfCancellationRequested();
            start(job);
            try
            {
                string path = job.Source.Path;
                if (job.Source.Format == Formats.Pdf)
                {
                    PdfReader.Check(path, job.Options.Pages);
                }
                else
                {
                    path = Path.Combine(work.Path, $"{parts.Count}.pdf");
                    using var pdf = new Pdf(path);
                    foreach (var page in Prepare(job.Source, job.Options, null, stop))
                        pdf.Add(page);
                    pdf.End();
                }

                parts.Add((job, path));
            }
            catch (Exception ex) when (ex is ConversionException or MagickException)
            {
                failed(job, ex);
            }
        }

        if (parts.Count == 0)
            return;
        var (folder, name) = PlaceFor(jobs);
        using var file = new SafeFile(folder, ".pdf");
        var (first, _) = PdfReader.Put([.. parts.Select(part => (part.Path, part.Job.Source.Format == Formats.Pdf ? part.Job.Options.Pages : null, part.Job.Source.Format == Formats.Pdf ? part.Job.Options.Edit.Turn : 0))], file.Path, _ => { }, stop);
        if (options.Quality == Quality.Small || options.MaxBytes is not null)
            PdfReader.Shrink(file.Path, options, _ => { }, stop);
        string kept = file.Keep(name, ".pdf", stop: stop, replace: options.Replace);
        for (int i = 0; i < parts.Count; i++)
            done(parts[i].Job, [kept], jobs.Count == 1 ? null : new Message("Page {0}", first[i]));
    }

    /// <summary>Where the PDF of all of them goes, and what it is called: like their folder, or like the first.</summary>
    internal static (string Folder, string Name) PlaceFor(IReadOnlyList<Job> jobs)
    {
        var (first, options) = (jobs[0].Source, jobs[0].Options);
        bool isFolder = first.Root is not null && jobs.All(job => job.Source.Root == first.Root);
        return (options.Folder ?? (isFolder ? first.Root! : Path.GetDirectoryName(first.Path)!), options switch
        {
            { FileName: null } when isFolder => new DirectoryInfo(first.Root!).Name,
            // It is not the first one again, and should not look like a copy of it.
            { FileName: null, NamePattern: null or "" } when jobs.Count > 1 => Together(),
            _ => options.NameFor(first),
        });

        // Of two, the first comes first. Of more, "Page 1 - Page 9" is what is in it, in whatever order.
        string Together()
        {
            string[] names = [.. jobs.Select(job => options.NameFor(job.Source))];
            if (names.Length > 2 && names[0] != names[^1])
                Array.Sort(names, NaturalOrder.Default);
            return Names.Together(names[0], names[^1], jobs.Count);
        }
    }

    private static void CheckSize(string path, Options options)
    {
        if (options.MaxBytes is { } most && new FileInfo(path).Length > most)
            throw new ConversionException(Problems.TooSmall);
    }

    private sealed record Page(int Width, int Height, int Turn, byte[] Data, string Filter, bool IsGray, byte[]? Profile);

    private static IEnumerable<Page> Prepare(Source source, Options options, long? limit, CancellationToken stop)
    {
        if (source.Format == Formats.Jpg && options.KeepsSize && !options.Edit.ChangesPicture && options.ExactQuality is null && options.Quality != Quality.Small
            && (limit is null || source.Size < limit - 2000) && Images.ReadFile(source.Path) is var jpg && Untouched(jpg) is { } photo)
        {
            CheckWhole(jpg);
            yield return photo;
            yield break;
        }

        var forPdf = options with { MaxBytes = limit is { } most ? Math.Max(2000, most - 3000) : null };
        using var pictures = Images.Read(source, options, all: source.Format == Formats.Tiff);
        foreach (var picture in pictures)
        {
            stop.ThrowIfCancellationRequested();
            var profile = picture.GetColorProfile()?.ToByteArray();
            // Drawings and screenshots stay exact. Photos would only get ten times as large from that.
            bool exact = limit is null && (source.Format == Formats.Png || source.Format == Formats.Svg || source.Format == Formats.Gif || source.Format == Formats.Bmp || source.Format == Formats.Ico || source.Format == Formats.Tiff);
            if (exact)
            {
                if (profile is not null)
                    picture.TransformColorSpace(ColorProfiles.SRGB);
                yield return Exact(picture);
            }
            else
            {
                var file = Images.Encode(picture, Formats.Jpg, forPdf, stop);
                yield return Untouched(file) ?? throw new ConversionException(Problems.Damaged);
            }
        }
    }

    /// <summary>Reads all of a photo, but at an eighth of its size, which is much faster.</summary>
    internal static void CheckWhole(byte[] jpg)
    {
        var settings = new MagickReadSettings { Format = MagickFormat.Jpeg };
        settings.SetDefine(MagickFormat.Jpeg, "size", "64x64");
        using var picture = new MagickImage();
        bool isDamaged = false;
        picture.Warning += (_, warning) => isDamaged |= Images.IsDamage(warning.Exception);
        picture.Read(jpg, settings);
        if (isDamaged)
            throw new ConversionException(Problems.Damaged);
    }

    /// <summary>What is inside a PNG is just what a PDF can hold too.</summary>
    private static Page Exact(IMagickImage<ushort> picture)
    {
        if (picture.HasAlpha)
        {
            picture.BackgroundColor = MagickColors.White;
            picture.Alpha(AlphaAction.Remove);
            picture.Alpha(AlphaAction.Off);
        }

        picture.Depth = 8;
        picture.Quality = 95;
        picture.Settings.Interlace = Interlace.NoInterlace;
        picture.Settings.SetDefine(MagickFormat.Png, "color-type", "2");
        picture.Settings.SetDefine(MagickFormat.Png, "bit-depth", "8");
        var png = picture.ToByteArray(MagickFormat.Png);
        using var data = new MemoryStream();
        for (int i = 8; i + 8 <= png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i));
            if (png.AsSpan(i + 4, 4).SequenceEqual("IDAT"u8))
                data.Write(png, i + 8, length);
            i += length + 12;
        }

        return new Page((int)picture.Width, (int)picture.Height, 1, data.ToArray(), "FlateDecode", false, null);
    }

    /// <summary>A JPG without what is only written about it, like where it was taken. The picture itself stays the same, byte for byte.</summary>
    /// <returns>Null for one with print colors, or that is not what it should be.</returns>
    private static Page? Untouched(byte[] jpg)
    {
        using var clean = new MemoryStream(jpg.Length);
        clean.Write(jpg, 0, 2);
        int width = 0, height = 0, colors = 0, turn = 1;
        var profile = new SortedDictionary<int, byte[]>();
        for (int i = 2; i + 4 <= jpg.Length;)
        {
            if (jpg[i] != 0xFF)
                return null;
            int marker = jpg[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(jpg.AsSpan(i + 2));
            if (i + 2 + length > jpg.Length || length < 2)
                return null;
            var content = jpg.AsSpan(i + 4, length - 2);
            if (marker == 0xDA)
            {
                clean.Write(jpg, i, jpg.Length - i);
                bool usual = colors is 1 or 3 && width > 0 && height > 0;
                return usual ? new Page(width, height, turn, clean.ToArray(), "DCTDecode", colors == 1, profile.Count > 0 ? [.. profile.Values.SelectMany(part => part)] : null) : null;
            }

            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC) && content.Length >= 6)
                (height, width, colors) = (BinaryPrimitives.ReadUInt16BigEndian(content[1..]), BinaryPrimitives.ReadUInt16BigEndian(content[3..]), content[5]);
            else if (marker == 0xE1 && content.StartsWith("Exif\0\0"u8))
                turn = new ExifProfile(content.ToArray()).GetValue(ExifTag.Orientation)?.Value is { } value and >= 1 and <= 8 ? value : turn;
            else if (marker == 0xE2 && content.StartsWith("ICC_PROFILE\0"u8) && content.Length > 14)
                profile[content[12]] = content[14..].ToArray();
            // The two that say how the colors are stored have to stay.
            if (marker is not (>= 0xE1 and <= 0xEF or 0xFE) || marker == 0xEE)
                clean.Write(jpg, i, length + 2);
            i += length + 2;
        }

        return null;
    }

    /// <summary>The file itself, written page by page, so that a thousand photos need no memory.</summary>
    private sealed class Pdf : IDisposable
    {
        private readonly FileStream _file;
        private readonly List<long> _places = [0, 0]; // 1 is the list of pages, 2 is the beginning
        private readonly List<int> _pages = [];

        public Pdf(string path)
        {
            _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            Write("%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n");
        }

        public int Pages => _pages.Count;

        public void Add(Page page)
        {
            bool lies = page.Turn >= 5;
            double wide = lies ? page.Height : page.Width, high = lies ? page.Width : page.Height;
            // As large as a sheet of paper, whatever the camera was.
            double scale = 842 / Math.Max(wide, high);
            string w = Number(wide * scale), h = Number(high * scale);
            string place = page.Turn switch
            {
                2 => $"-{w} 0 0 {h} {w} 0",
                3 => $"-{w} 0 0 -{h} {w} {h}",
                4 => $"{w} 0 0 -{h} 0 {h}",
                5 => $"0 -{h} -{w} 0 {w} {h}",
                6 => $"0 -{h} {w} 0 0 {h}",
                7 => $"0 {h} {w} 0 0 0",
                8 => $"0 {h} -{w} 0 {w} 0",
                _ => $"{w} 0 0 {h} 0 0",
            };
            string colors = page.IsGray ? "/DeviceGray" : "/DeviceRGB";
            if (page.Profile is { } profile)
                colors = $"[/ICCBased {Stream($"/N {(page.IsGray ? 1 : 3)} /Alternate {colors}", profile)} 0 R]";
            string how = page.Filter == "FlateDecode" ? $"/Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 3 /BitsPerComponent 8 /Columns {page.Width} >>" : "/Filter /DCTDecode";
            int picture = Stream($"/Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} /ColorSpace {colors} /BitsPerComponent 8 {how}", page.Data);
            int content = Stream("", Encoding.ASCII.GetBytes($"q {place} cm /P Do Q"));
            _pages.Add(Begin());
            Write($"<< /Type /Page /Parent 1 0 R /MediaBox [0 0 {w} {h}] /Resources << /XObject << /P {picture} 0 R >> >> /Contents {content} 0 R >>\nendobj\n");
        }

        public void End()
        {
            _places[0] = _file.Position;
            Write($"1 0 obj\n<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', _pages.Select(page => $"{page} 0 R"))}] >>\nendobj\n");
            _places[1] = _file.Position;
            Write("2 0 obj\n<< /Type /Catalog /Pages 1 0 R >>\nendobj\n");
            long table = _file.Position;
            Write($"xref\n0 {_places.Count + 1}\n0000000000 65535 f \n");
            foreach (long place in _places)
                Write(place.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
            Write($"trailer\n<< /Size {_places.Count + 1} /Root 2 0 R >>\nstartxref\n{table}\n%%EOF\n");
        }

        private int Begin()
        {
            _places.Add(_file.Position);
            Write($"{_places.Count} 0 obj\n");
            return _places.Count;
        }

        private int Stream(string details, byte[] data)
        {
            int number = Begin();
            Write($"<< {details} /Length {data.Length} >>\nstream\n");
            _file.Write(data);
            Write("\nendstream\nendobj\n");
            return number;
        }

        private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        private void Write(string text) => _file.Write(Encoding.Latin1.GetBytes(text));
        public void Dispose() => _file.Dispose();
    }
}
