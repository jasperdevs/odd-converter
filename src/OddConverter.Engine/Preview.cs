using ImageMagick;

namespace OddConverter.Engine;

/// <summary>How large a result will be, before it is made.</summary>
/// <param name="IsExact">It was made to find out. Otherwise it is from a few moments of it.</param>
public readonly record struct Guess(long Bytes, bool IsExact)
{
    /// <summary>How large the picture will be in pixels, if that is not like the original.</summary>
    public (int Width, int Height)? Pixels { get; init; }

    /// <summary>Whether another size was asked for, and it stays as large as it was, since nothing is enlarged.</summary>
    public bool KeepsPixels { get; init; }

    /// <summary>How many pictures a second a video will have, if they become fewer.</summary>
    public double? Fps { get; init; }

    /// <summary>Good to know before it is made.</summary>
    public Message? Note { get; init; }

    /// <summary>Why it won't work.</summary>
    public Message? Problem { get; init; }
}

/// <summary>Shows what is in a file and what would become of it, without making anything that stays.</summary>
public static class Preview
{
    /// <summary>What a video or sound is like.</summary>
    /// <param name="Size">How large its picture is, as it is seen. Nothing for sound.</param>
    public sealed record About(TimeSpan Length, (int Width, int Height) Size, bool HasSound);

    public static async Task<About> AboutAsync(Source source, CancellationToken stop = default) => await Task.Run(() =>
    {
        var info = MediaInfo.Read(source.Path, stop);
        var length = info.Length > TimeSpan.Zero ? info.Length : Ffmpeg.Measure(source.Path, stop);
        return new About(length, info.Video?.Shown ?? default, info.Sound is not null);
    }, stop).ConfigureAwait(false);

    /// <summary>The picture itself, a page of a PDF, or a moment of a video, as a PNG that every window can show.</summary>
    /// <param name="longest">The most pixels at its longer side.</param>
    /// <param name="page">Of a PDF, from 0.</param>
    /// <returns>Also how large the original is.</returns>
    public static async Task<(byte[] Png, int Width, int Height)> PictureAsync(Source source, int longest, TimeSpan at = default, int page = 0, CancellationToken stop = default) => await Task.Run(() =>
    {
        if (source.Format.Kind == Kind.Video)
            return Moment(source, at, Edit.None, longest, stop);
        using var picture = source.Format == Formats.Pdf ? PdfReader.DrawOne(source, page, new Options { MaxPixels = longest }) : Images.Read(source, new Options(), all: false)[0];
        int width = (int)picture.Width, height = (int)picture.Height;
        return (ToPng(picture, longest), width, height);
    }, stop).ConfigureAwait(false);

    /// <summary>A small picture of it for a list, as a PNG. This is quicker than <see cref="PictureAsync"/>.</summary>
    public static Task<byte[]> SmallAsync(Source source, int longest, CancellationToken stop) => source.Format != Formats.Jpg
        ? Task.Run(async () => (await PictureAsync(source, longest, TimeSpan.Zero, 0, stop).ConfigureAwait(false)).Png, stop)
        : Task.Run(() =>
        {
            // A JPG can be read at an eighth of its size, without the rest of the work.
            var settings = new MagickReadSettings { Format = MagickFormat.Jpeg };
            settings.SetDefine(MagickFormat.Jpeg, "size", $"{longest * 2}x{longest * 2}");
            using var picture = new MagickImage(Images.ReadFile(source.Path), settings);
            picture.AutoOrient();
            return ToPng(picture, longest);
        }, stop);

    /// <summary>A picture from <see cref="PictureAsync"/>, turned and mirrored.</summary>
    public static Task<byte[]> TurnAsync(byte[] png, Edit edit, CancellationToken stop) => Task.Run(() =>
    {
        using var picture = new MagickImage(png, MagickFormat.Png);
        Images.Change(picture, edit);
        picture.Quality = 10;
        return picture.ToByteArray(MagickFormat.Png32);
    }, stop);

    /// <summary>Pictures from a video, evenly spread, for the strip that it is cut on.</summary>
    /// <param name="found">Called on any thread with each as soon as it is there.</param>
    public static Task MomentsAsync(Source source, TimeSpan length, int count, int height, Action<int, byte[]> found, CancellationToken stop) => Task.Run(() =>
    {
        var video = MediaInfo.Read(source.Path, stop).Video ?? throw new ConversionException("There is only sound in this file, and no picture.");
        using var folder = new TemporaryFolder();
        // A short video is read once from its beginning to its end. In a long one that would take too long.
        if (length < TimeSpan.FromSeconds(60))
        {
            // With so few for each second, FFmpeg takes each from the middle of its time.
            Media.Small(source, video, TimeSpan.Zero, count / length.TotalSeconds, count, height, Path.Combine(folder.Path, "all-%02d.png"), stop);
            for (int i = 0; i < count; i++)
                Show(i, Path.Combine(folder.Path, $"all-{i + 1:00}.png"));
            return;
        }

        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = stop }, i =>
        {
            try
            {
                Media.Small(source, video, length * ((i + 0.5) / count), null, 1, height, Path.Combine(folder.Path, $"at{i}-%02d.png"), stop);
                Show(i, Path.Combine(folder.Path, $"at{i}-01.png"));
            }
            catch (Exception ex) when (ex is FfmpegException or IOException)
            {
                // One picture less in the strip.
            }
        });

        void Show(int i, string file)
        {
            if (File.Exists(file))
                found(i, File.ReadAllBytes(file));
        }
    }, stop);

    /// <summary>What a sound looks like from its beginning to its end, grey on nothing, to be seen on dark and on light.</summary>
    /// <returns>In so many pieces.</returns>
    public static Task<byte[][]> WaveAsync(Source source, int count, int width, int height, CancellationToken stop) => Task.Run(() =>
    {
        using var folder = new TemporaryFolder();
        string file = Path.Combine(folder.Path, "wave.png");
        // A few thousand values for a second are enough to see where it is loud.
        Ffmpeg.Run(["-i", "file:" + source.Path, "-filter_complex", $"[0:a:0]aresample=8000,aformat=channel_layouts=mono,showwavespic=s={width}x{height}:colors=#808080:scale=sqrt", "-frames:v", "1", file], null, stop);
        using var wave = new MagickImage(file);
        return Enumerable.Range(0, count).Select(i =>
        {
            using var piece = wave.CloneArea(i * width / count, 0, (uint)(width / count), (uint)height);
            return piece.ToByteArray(MagickFormat.Png32);
        }).ToArray();
    }, stop);

    private static (byte[], int, int) Moment(Source source, TimeSpan at, Edit edit, int longest, CancellationToken stop)
    {
        var video = MediaInfo.Read(source.Path, stop).Video ?? throw new ConversionException("There is only sound in this file, and no picture.");
        using var folder = new TemporaryFolder();
        string file = Path.Combine(folder.Path, "moment.png");
        Media.Frame(source, video, at, edit, file, stop);
        using var picture = new MagickImage(file);
        int width = (int)picture.Width, height = (int)picture.Height;
        return (ToPng(picture, longest), width, height);
    }

    private static byte[] ToPng(IMagickImage<ushort> picture, int longest)
    {
        if (picture.GetColorProfile() is not null)
            picture.TransformColorSpace(ColorProfiles.SRGB);
        if (Math.Max(picture.Width, picture.Height) > longest)
            picture.Thumbnail((uint)longest, (uint)longest);
        picture.Depth = 8;
        picture.Quality = 10;
        return picture.ToByteArray(MagickFormat.Png32);
    }

    /// <summary>What a picture would become, and how large it would be.</summary>
    public static async Task<(byte[] Png, Guess Size, Message? Note)> ResultAsync(Source source, Format target, Options options, int longest, CancellationToken stop = default) => await Task.Run(() =>
    {
        using var folder = new TemporaryFolder();
        var (files, note) = Conversion.Convert(source, target, Alone(options, folder), _ => { }, stop);
        var made = Source.Open(files[0]);
        long size = files.Sum(file => new FileInfo(file).Length);
        using var picture = made.Format == Formats.Pdf ? PdfReader.DrawOne(made, 0, new Options { MaxPixels = longest }) : Images.Read(made, new Options(), all: false)[0];
        return (ToPng(picture, longest), new Guess(size, true), note);
    }, stop).ConfigureAwait(false);

    /// <summary>How large a picture or video is, as it is seen. Null when nobody can say.</summary>
    internal static (int Width, int Height)? PixelsOf(string path, Format format)
    {
        try
        {
            if (format.Kind == Kind.Video)
                return MediaInfo.Read(path, default).Video?.Shown;
            if (format.Kind != Kind.Picture)
                return null;
            var picture = new MagickImageInfo(path);
            var (width, height) = ((int)picture.Width, (int)picture.Height);
            return picture.Orientation >= Orientation.LeftTop ? (height, width) : (width, height);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static Options Alone(Options options, TemporaryFolder folder) => options with { Folder = folder.Path, FileName = null, NamePattern = null, Replace = null, OnePdf = false, Join = false, KeepDates = false, LeaveSame = false, KeepPicture = options.KeepPicture || options.LeaveSame && (options.RemoveLocation || options.RemoveDetails) };

    /// <summary>How large a result will be. Pictures and documents are made to find out, and of long videos three short parts.</summary>
    /// <returns>Null when nobody can tell without doing all the work, or it would fail.</returns>
    public static async Task<Guess?> SizeAsync(Source source, Format target, Options options, CancellationToken stop = default) => await Task.Run(() =>
    {
        using var way = GiveWay.While();
        try
        {
            return Size(source, target, options, stop);
        }
        catch (NothingToDoException)
        {
            return new Guess(source.Size, true);
        }
        catch (ConversionException ex)
        {
            return new Guess(source.Size, false) { Problem = ex.Reason };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (Guess?)null;
        }
    }, stop).ConfigureAwait(false);

    /// <summary>The same for videos or sounds that become one, and why some of them can't be in it.</summary>
    public static async Task<(Guess? Whole, IReadOnlyList<(Job Job, Message Reason)> Problems)> JoinedAsync(IReadOnlyList<Job> jobs, CancellationToken stop = default) => await Task.Run(() =>
    {
        if (!Ffmpeg.IsReady)
            return ((Guess?)null, (IReadOnlyList<(Job, Message)>)[]);
        var read = jobs.AsParallel().AsOrdered().WithDegreeOfParallelism(4).WithCancellation(stop).Select<Job, (Job Job, Media.Part? Part, Message? Problem)>(job =>
        {
            try
            {
                return (job, Media.ReadPart(job, stop), null);
            }
            catch (ConversionException ex)
            {
                return (job, null, ex.Reason);
            }
        }).ToList();
        List<(Job, Message)> problems = [.. read.Where(one => one.Problem is not null).Select(one => (one.Job, one.Problem!))];
        List<Media.Part> parts = [.. read.Select(one => one.Part).OfType<Media.Part>()];
        try
        {
            return (parts.Count == 0 ? null : Joined(parts, jobs[0].Target, jobs[0].Options, stop), problems);
        }
        catch (ConversionException ex)
        {
            return (new Guess(jobs.Sum(job => job.Source.Size), false) { Problem = ex.Reason }, problems);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, problems);
        }
    }, stop).ConfigureAwait(false);

    private static Guess Joined(List<Media.Part> parts, Format target, Options options, CancellationToken stop)
    {
        if (Media.AreAlike(parts, target, options))
            return new(parts.Sum(part => part.Job.Source.Size), false);
        double seconds = parts.Sum(part => part.Seconds);
        const double Each = 2;
        const int Places = 5;
        bool isAll = seconds <= Each * Places;
        var moments = isAll ? parts : [.. Enumerable.Range(0, Places).Select(i => At((i + 0.5) / Places * seconds))];
        using TemporaryFolder made = new(), work = new();
        string path = Path.Combine(made.Path, "moments" + target.Extension);
        Media.JoinMoments(parts, moments, target, options with { MaxBytes = null }, path, work.Path, stop);
        double bytes = new FileInfo(path).Length * (seconds / moments.Sum(part => part.Seconds));
        var guess = new Guess((long)Math.Min(bytes, options.MaxBytes ?? double.MaxValue), false);
        if (target.Kind != Kind.Video)
            return guess;

        var (width, height, fps) = Media.WholeOf(parts, options);
        if (bytes > options.MaxBytes)
        {
            var fit = Media.Fit.Choose(options.MaxBytes.Value * 8 * 0.97 / seconds, width, height, fps, !options.RemoveSound && parts.Exists(part => part.Info.Sound is not null)) ?? throw new ConversionException(Media.VideoTooLong);
            (width, height, fps) = (fit.Width, fit.Height, fit.Fps);
        }

        // Some of them become larger or smaller by it, which is better known before.
        bool isSame = parts.TrueForAll(part => part.Size == (width, height)), isAsFast = parts.TrueForAll(part => Math.Abs(part.Info.Video!.Fps - fps) < 1);
        return guess with { Pixels = isSame && options.KeepsSize ? null : (width, height), KeepsPixels = isSame, Fps = isAsFast && options.Fps is null ? null : fps };

        Media.Part At(double middle)
        {
            double before = 0;
            var part = parts.Find(part => (before += part.Seconds) > middle) ?? parts[^1];
            double length = Math.Min(Each, part.Seconds), from = Math.Clamp(middle - (before - part.Seconds) - length / 2, 0, part.Seconds - length);
            var start = part.Edit.Start + TimeSpan.FromSeconds(from);
            var edit = part.Edit with { Start = start, End = start + TimeSpan.FromSeconds(length) };
            return new(new Job(part.Job.Source, part.Job.Target, part.Job.Options with { Edit = edit }), part.Info with { Length = TimeSpan.FromSeconds(length) });
        }
    }

    private static Guess? Size(Source source, Format target, Options options, CancellationToken stop)
    {
        using var folder = new TemporaryFolder();
        options = Alone(options, folder);
        if (source.Format.Kind is not (Kind.Video or Kind.Sound) || target.Kind is not (Kind.Video or Kind.Sound) && target != Formats.Gif)
        {
            if (source.Size > 150_000_000)
                return null;
            // A large photo takes seconds. A quarter of it from its middle says enough.
            if (source is { Size: > 1_500_000, Format.Kind: Kind.Picture, IsAnimated: false } && target.Kind == Kind.Picture && options is { MaxBytes: null, KeepsSize: true, KeepPicture: false, Edit.Crop: null })
            {
                var (part, said) = Conversion.Convert(source, target, options with { Edit = options.Edit with { Crop = Crop.Part(0.25, 0.25, 0.5, 0.5) } }, _ => { }, stop);
                return new(new FileInfo(part[0]).Length * 4, false) { Note = said };
            }

            var (files, note) = Conversion.Convert(source, target, options, _ => { }, stop);
            return new(files.Sum(file => new FileInfo(file).Length), true) { Pixels = NewPixels(files), Note = note, KeepsPixels = NewPixels(files) is { } now && now == PixelsOf(source.Path, source.Format) };
        }

        if (!Ffmpeg.IsReady)
            return null;
        if (Conversion.FitsAlready(source, target, options))
            return new(source.Size, true);
        var info = MediaInfo.Read(source.Path, stop);
        if (info.Length <= TimeSpan.Zero)
            return null;
        var length = options.Edit.LengthOf(info.Length);
        Media.CheckSmallest(info, target, options, length);
        double share = length / info.Length;
        if (target.Kind == Kind.Video && info.Video is not null && Media.IsCopied(source, info with { Length = length }, target, options))
        {
            var begins = options.Edit.Start > TimeSpan.Zero ? Media.StartOfCopy(source, info.Video, options.Edit.Start, stop).Begins : TimeSpan.Zero;
            long about = (long)(source.Size * (length + options.Edit.Start - begins) / info.Length);
            var turned = options.Edit.Turned(info.Video.Shown);
            // Parts of a video differ a lot in size. To copy one takes no longer than to look at it.
            if (options.Edit.ChangesLength && about < 300_000_000)
            {
                var (files, _) = Conversion.Convert(source, target, options, _ => { }, stop);
                about = files.Sum(file => new FileInfo(file).Length);
            }

            return new(about, false) { Note = Media.BeginsEarlier(options.Edit.Start, begins), Pixels = turned == info.Video.Shown && options.KeepsSize ? null : turned, KeepsPixels = turned == info.Video.Shown, Fps = options.Fps is null ? null : info.Video.Fps };
        }

        var again = target.Kind == Kind.Video && info.Video is not null ? Media.Again(source, info with { Length = length }, target, options) : null;
        (int, int)? pixels = null;
        double? fewer = null;
        if (target.Kind == Kind.Video && info.Video is { } video)
            Plan(false);
        long most = Math.Min(options.MaxBytes ?? long.MaxValue, Media.MostBytes(info, target, options, length) ?? long.MaxValue);
        if (target == Formats.Gif && length.TotalSeconds > 2)
            return Moving();
        if (length.TotalSeconds <= 8)
            return Part(options.Edit.Start, length) is { } all ? Found(all) : null;

        // From the beginning, the middle and the end of it. What a file takes that does not grow is counted once too often, which is little.
        const double Each = 2;
        double bytes = 0;
        foreach (double at in new[] { 0.15, 0.5, 0.85 })
        {
            if (Part(options.Edit.Start + length * at - TimeSpan.FromSeconds(Each / 2), TimeSpan.FromSeconds(Each)) is not { } part)
                return null;
            bytes += part;
        }

        return Found(bytes / (3 * Each) * length.TotalSeconds);

        Guess Found(double size)
        {
            // Then it becomes less sharp than it would by itself. For a GIF that is only known once it is made.
            if (size > options.MaxBytes * (target == Formats.Gif ? 0.8 : 1))
            {
                pixels = null;
                fewer = null;
                if (target.Kind == Kind.Video)
                    Plan(true);
            }

            return new((long)Math.Min(size, most), false) { Pixels = pixels, Fps = fewer, Note = again, KeepsPixels = pixels is not null && pixels == info.Video?.Shown };
        }

        void Plan(bool isTooLarge)
        {
            var (width, height, fps) = Media.Plan(source, info with { Length = length }, target, options, isTooLarge);
            // Who asks for a size or for more pictures has to see it when nothing comes of that.
            pixels = (width, height) == info.Video!.Shown && options.KeepsSize ? null : (width, height);
            fewer = fps ?? (options.Fps is null ? null : info.Video.Fps);
        }

        (int, int)? NewPixels(string[] files) =>
            files.Length == 1 && target.Kind == Kind.Picture && target != Formats.Ico && !options.KeepPicture && source.Format.Kind is Kind.Picture or Kind.Video
            && PixelsOf(files[0], target) is { } now && (!options.KeepsSize || now != PixelsOf(source.Path, source.Format)) ? now : null;

        // A GIF has its first picture whole and of the others only what changed, so one alone says how to count the rest.
        Guess? Moving()
        {
            const double Moment = 0.6;
            double fps = Math.Min(options.Fps ?? Media.UsualGif(options).Fps, info.Video?.Fps is > 0 and var own ? Math.Min(50, own) : 50), sum = 0;
            double[] places = [0.15, 0.5, 0.8];
            foreach (double at in places)
            {
                if (Part(options.Edit.Start + length * at, TimeSpan.FromSeconds(Moment)) is not { } part)
                    return null;
                sum += part;
            }

            if (Part(options.Edit.Start + length * places[1], TimeSpan.FromSeconds(1 / fps)) is not { } first)
                return null;
            double more = Math.Max(0, sum / places.Length - first) / Math.Max(1, Moment * fps - 1);
            return Found(first + more * (length.TotalSeconds * fps - 1));
        }

        long? Part(TimeSpan from, TimeSpan time)
        {
            var (files, _) = Conversion.Convert(source, target, options with { MaxBytes = null, Edit = options.Edit with { Start = from, End = from + time } }, _ => { }, stop);
            if (target == Formats.Gif)
                pixels = NewPixels(files);
            return files.Sum(file => new FileInfo(file).Length);
        }
    }
}
