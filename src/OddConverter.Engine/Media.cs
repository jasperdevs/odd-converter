using System.Globalization;
using System.Text;
using ImageMagick;

namespace OddConverter.Engine;

/// <summary>Converts video, sound, moving pictures and subtitles with FFmpeg.</summary>
internal static partial class Media
{
    /// <summary>What each kind of file can hold without problems in common players.</summary>
    private static readonly Dictionary<Format, (string[] Video, string[] Sound)> Holds = new()
    {
        [Formats.Mp4] = (["h264", "hevc", "av1", "mpeg4"], ["aac", "mp3", "ac3", "eac3", "alac"]),
        [Formats.Mov] = (["h264", "hevc", "prores", "mpeg4", "mjpeg"], ["aac", "mp3", "ac3", "eac3", "alac", "pcm_s16le", "pcm_s24le", "pcm_s16be", "pcm_s24be"]),
        [Formats.WebM] = (["vp8", "vp9", "av1"], ["opus", "vorbis"]),
    };

    internal static readonly Message
        OnlyCopies = "This Dolby Vision video can only be copied as it is. Choose “Keep as it is” in the options.",
        VideoTooLong = "This video is too long to get that small.",
        SoundTooLong = "This is too long to get that small.";

    /// <summary>Why a video is made anew where someone would expect a copy. MKV holds almost everything, and promises nothing.</summary>
    internal static Message? Again(Source source, MediaInfo info, Format target, Options options)
    {
        if (options is { Goal: VideoGoal.KeepAsIs, MaxBytes: null } && target != Formats.Mkv)
            return "It can't be kept as it is like this, so it is encoded again.";
        if (target.Id is not ("mp4" or "mov") || options.Edit.Start == TimeSpan.Zero)
            return null;
        bool onlyCut;
        try
        {
            onlyCut = Decide(source, info, target, options with { Edit = options.Edit with { Start = TimeSpan.Zero } }).Copies;
        }
        catch (NothingToDoException)
        {
            onlyCut = true;
        }

        return onlyCut ? new("It is cut exactly, so it is encoded again. \"Keep as it is\" copies it.") : null;
    }

    internal static Message? WhyLeft(Source source, Format target, Options options)
    {
        try
        {
            _ = Decide(source, MediaInfo.Read(source.Path, default), target, options);
            return null;
        }
        catch (NothingToDoException ex)
        {
            return ex.Reason;
        }
        catch (Exception ex) when (ex is FfmpegException or ConversionException or IOException)
        {
            return null; // it is said when it is converted
        }
    }

    /// <summary>How much work a video is, in comparison to the bytes of a photo. A short one with many bytes is done sooner than a long one with few.</summary>
    internal static double? WorkFor(Source source, Format target, Options options, CancellationToken stop)
    {
        try
        {
            var info = MediaInfo.Read(source.Path, stop);
            if (info.Video is not { } video || info.Length <= TimeSpan.Zero)
                return null;
            info = info with { Length = options.Edit.LengthOf(info.Length) };
            var plan = Decide(source, info, target, options);
            double perPixel = CodecFor(target, options) switch { VideoCodec.H264 => 0.4, VideoCodec.H265 => 1.2, _ => 4 };
            return plan.Copies ? source.Size * 0.02 : Math.Max(1, plan.Width * (double)plan.Height * Math.Max(1, options.Fps ?? video.Fps) * info.Length.TotalSeconds * perPixel);
        }
        catch (Exception ex) when (ex is FfmpegException or ConversionException or NothingToDoException or IOException)
        {
            return null;
        }
    }

    /// <summary>Whether a new video of this format can have the codec.</summary>
    public static bool CanHold(Format format, VideoCodec codec) =>
        codec == VideoCodec.Auto || (format == Formats.WebM ? codec is VideoCodec.Vp9 or VideoCodec.Av1 : format != Formats.Mov || codec is VideoCodec.H264 or VideoCodec.H265);

    internal static Message? BeginsEarlier(TimeSpan start, TimeSpan begins) =>
        start - begins > TimeSpan.FromSeconds(0.05) ? new("It begins at {0}, because only from there it can be copied.", Edit.Time(begins)) : null;

    /// <summary>A copy can only begin at a picture that is whole by itself. There is one every few seconds.</summary>
    /// <returns>Where to look for it, and where it is.</returns>
    internal static (TimeSpan Seek, TimeSpan Begins) StartOfCopy(Source source, VideoStream video, TimeSpan start, CancellationToken stop)
    {
        foreach (int back in new[] { 0, 1, 4, 12, 40 })
        {
            var seek = start - TimeSpan.FromSeconds(back);
            if (seek <= TimeSpan.Zero)
                break;
            // Some kinds of files go to the next one instead of the one before.
            if (First(seek) is not { } begins || begins > start + TimeSpan.FromSeconds(0.02))
                continue;
            if (begins <= TimeSpan.Zero)
                return default;
            // The sound begins where it was looked for, so that has to be close.
            if (begins - seek > TimeSpan.FromSeconds(0.2) && begins - TimeSpan.FromSeconds(0.1) is var closer && First(closer) is { } same && (same - begins).Duration() < TimeSpan.FromSeconds(0.02))
                seek = closer;
            return (seek, begins);
        }

        return default;

        TimeSpan? First(TimeSpan seek)
        {
            double? unit = null, first = null;
            Ffmpeg.Start(["-hide_banner", "-loglevel", "error", "-nostdin", "-ss", Ffmpeg.Number(seek.TotalSeconds), "-i", "file:" + source.Path, "-map", $"0:{video.Index}", "-c", "copy", "-frames:v", "1", "-f", "framecrc", "-"], null, null, TimeSpan.FromMinutes(1), stop, line =>
            {
                if (line.StartsWith("#tb 0:", StringComparison.Ordinal) && line[6..].Split('/') is [var one, var many])
                    unit = double.Parse(one, CultureInfo.InvariantCulture) / double.Parse(many, CultureInfo.InvariantCulture);
                else if (unit is { } each && line.Split(',') is { Length: > 4 } words && double.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double at))
                    first ??= at * each;
            });
            return first is { } found ? seek + TimeSpan.FromSeconds(found) : null;
        }
    }

    /// <summary>Whether it is about a size that can't be reached.</summary>
    public static bool IsAboutSize(Message problem) => problem == VideoTooLong || problem == SoundTooLong || problem.Text.Contains("can't get smaller", StringComparison.Ordinal);

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        if (Conversion.FitsAlready(source, target, options))
            throw new NothingToDoException(NothingToDoException.FitsAlready);
        try
        {
            var info = MediaInfo.Read(source.Path, stop);
            if (info.Video is null && info.Sound is null)
                throw new ConversionException(Problems.Damaged);
            if (info.Length <= TimeSpan.Zero && Ffmpeg.Measure(source.Path, stop) is { TotalSeconds: > 0 } length)
                info = info with { Length = length, Kbps = (int)(source.Size / 125 / length.TotalSeconds) };
            if (target.Kind == Kind.Picture && target != Formats.Gif)
                return ConvertToPicture(source, info, target, options, stop);
            if (target.Kind == Kind.Subtitles)
                return TakeTexts(source, info, target, options, stop);
            if (options.Edit.ChangesLength)
                info = info with { Length = options.Edit.LengthOf(info.Length) };
            if (target.Kind == Kind.Sound)
                return ConvertSound(source, info, target, options, progress, stop);
            if (info.Video is null)
                throw new ConversionException("There is only sound in this file, and no picture.");
            return target == Formats.Gif ? ConvertToGif(source, info, options, progress, stop) : ConvertVideo(source, info, target, options, progress, stop);
        }
        catch (FfmpegException ex)
        {
            throw new ConversionException(ex.Explain(), ex);
        }
    }

    /// <summary>The picture that someone chose, or the first one.</summary>
    private static (string[], Message?) ConvertToPicture(Source source, MediaInfo info, Format target, Options options, CancellationToken stop)
    {
        var video = info.Video ?? throw new ConversionException("There is only sound in this file, and no picture.");
        using var folder = new TemporaryFolder();
        string picture = Path.Combine(folder.Path, "picture.png");
        Frame(source, video, options.Edit.Start, options.Edit, picture, stop);
        // 720p is how high it is, as in the video, and not its longest side as in a photo.
        if (options.MaxPixels is { } height && Preview.PixelsOf(picture, Formats.Png) is { } size && Math.Min(size.Width, size.Height) is var side)
            options = options with { MaxPixels = side <= height ? null : (int)Math.Round((double)height * Math.Max(size.Width, size.Height) / side) };
        var (files, note) = Images.Convert(Source.Open(picture), target, options with { Folder = Conversion.FolderOf(source, options), FileName = options.FileName ?? options.NameFor(source) + target.Extension, Edit = Edit.None, KeepDates = false, IsTaken = true }, _ => { }, stop);
        return (files, note);
    }

    /// <summary>The first subtitles of a video that are text.</summary>
    private static (string[], Message?) TakeTexts(Source source, MediaInfo info, Format target, Options options, CancellationToken stop)
    {
        if (info.Texts.FirstOrDefault(text => text.IsText) is not { } first)
            throw new ConversionException(info.Texts.Count > 0 ? "Its subtitles are pictures, so there is no text to take out." : "There are no subtitles in it.");
        using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
        Ffmpeg.Run([.. Input(source, options.Edit), "-map", $"0:{first.Index}", "-f", target.Id switch { "vtt" => "webvtt", _ => target.Id }, "file:" + file.Path], null, stop);
        int more = info.Texts.Count(text => text.IsText) - 1;
        return ([file.Keep(source, options, target.Extension, stop)], more > 0 ? new("It has {0} more subtitles. This is the first.", more) : null);
    }

    /// <summary>Those in a file beside the video that has its name, or else the first ones inside it.</summary>
    /// <returns>The name of a file in <paramref name="folder"/>. Whole paths would need marks that differ between systems.</returns>
    private static string SubtitlesToDraw(Source source, MediaInfo info, string folder, CancellationToken stop)
    {
        foreach (string extension in new[] { ".ass", ".ssa", ".srt", ".vtt" })
        {
            string beside = Path.ChangeExtension(source.Path, extension);
            if (!File.Exists(beside))
                continue;
            File.WriteAllText(Path.Combine(folder, "texts" + extension), Texts.Read(beside, out _), new UTF8Encoding(false));
            return "texts" + extension;
        }

        if (info.Texts.FirstOrDefault(text => text.IsText) is not { } first)
            throw new ConversionException(info.Texts.Count > 0 ? "Its subtitles are pictures, so there is no text to draw." : "There are no subtitles in it, and no file with its name beside it.");
        string file = first.Codec is "ass" or "ssa" ? "texts.ass" : "texts.srt";
        Ffmpeg.Run(["-i", "file:" + source.Path, "-map", $"0:{first.Index}", "file:" + Path.Combine(folder, file)], null, stop);
        return file;
    }

    // Video

    private static (string[], Message?) ConvertVideo(Source source, MediaInfo info, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        var video = info.Video!;
        var edit = options.Edit;
        var (copies, onlySmaller, seen, width, height, resized, fewerFrames, isTooLarge, onlyNoted) = Decide(source, info, target, options);
        if (!copies && video.DolbyProfile == 5)
            throw new ConversionException(OnlyCopies);

        Message? note = null, earlier = null;
        var length = info.Length;
        bool isWhole = true;
        using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
        using var logs = new TemporaryFolder();
        var codecToUse = CodecFor(target, options);
        string? drawn = options.DrawSubtitles ? SubtitlesToDraw(source, info, logs.Path, stop) : null;

        if (copies)
        {
            if (edit.Start > TimeSpan.Zero)
            {
                // What comes before the start would stay in the file, hidden from players but not from people who look for it.
                var (seek, begins) = StartOfCopy(source, video, edit.Start, stop);
                earlier = BeginsEarlier(edit.Start, begins);
                info = info with { Length = info.Length + edit.Start - begins };
                edit = edit with { Start = seek };
            }

            Run(["-c:v", "copy", .. video.Codec == "hevc" && target != Formats.Mkv ? ["-tag:v", "hvc1"] : Array.Empty<string>()], null, null, 0, 0, 1);
        }
        else if (isTooLarge)
        {
            FitInto(options.MaxBytes!.Value);
        }
        else
        {
            var filters = Filters(video, edit, codecToUse, width, height, resized, fewerFrames ? options.Fps : null, drawn);
            double work = (double)width * height * Math.Max(24, video.Fps) * info.Length.TotalSeconds;
            // A processor makes smaller files that look the same. For a short video that is worth waiting for.
            bool graphics = options.GraphicsCard == GraphicsCard.Always || options.GraphicsCard == GraphicsCard.Auto && options.Quality != Quality.Best && work > 3e9;
            bool done = false;
            if (graphics && GraphicsEncoders.For(codecToUse, stop) is { } encoder)
            {
                try
                {
                    Run(Encoder(encoder, video, options, VideoKbps()), filters, null, 0, 0, 1);
                    done = true;
                }
                catch (FfmpegException)
                {
                    // The processor can do it too. If the file itself is the problem, that comes out now.
                    GraphicsEncoders.Forget(codecToUse);
                }
            }

            if (!done)
                Run(Encoder(Software(codecToUse), video, options, VideoKbps()), filters, null, 0, 0, 1);
        }

        if (onlySmaller && !resized && !fewerFrames && new FileInfo(file.Path).Length >= source.Size)
            throw NothingToDoException.NotSmaller(source, options);
        // The original was small enough, but not everything stays that small in another format.
        if (options.MaxBytes is { } most && new FileInfo(file.Path).Length > most)
        {
            if (video.DolbyProfile == 5)
                throw new ConversionException(OnlyCopies);
            copies = false;
            (edit, info, earlier) = (options.Edit, info with { Length = length }, null);
            FitInto(most);
        }

        note = Check(file.Path, info, stop) ?? (isWhole ? note is { IsLoss: true } ? note : earlier ?? note : Problems.PartsDamaged);
        if (!copies)
            note ??= Again(source, info, target, options);
        if (video.IsHdr && !copies && codecToUse is VideoCodec.H264 or VideoCodec.Vp9)
            note ??= "It was HDR. Its colors are adjusted, so it looks right everywhere.";
        return ([file.Keep(source, options, target.Extension, stop)], note);

        // MKV and WebM only say how much everything takes together.
        int VideoKbps() => KbpsOf(info, video);

        void Run(string[] codec, string? filters, int? soundBits, int pass, double from, double to)
        {
            bool cutsCopy = copies && edit.Start > TimeSpan.Zero;
            List<string> arguments = [.. copies && onlyNoted ? ["-display_rotation:v:0", $"{(video.Rotation - edit.Turn + 720) % 360}"] : Array.Empty<string>(), .. cutsCopy ? ["-noaccurate_seek"] : Array.Empty<string>(), .. Input(source, edit), "-map", $"0:{video.Index}"];
            // Everything that is in the file is played, also what comes before the place that was looked for.
            if (cutsCopy)
                arguments.AddRange(["-avoid_negative_ts", "make_zero"]);
            if (filters is not null)
                arguments.AddRange(["-vf", filters]);
            arguments.AddRange(codec);
            if (pass > 0)
                arguments.AddRange(["-pass:v", pass.ToString(CultureInfo.InvariantCulture), "-passlogfile:v", "pass"]);
            if (pass != 1)
            {
                AddSound(arguments, soundBits);
                if (drawn is null)
                    note ??= AddTexts(arguments);
                AddDetails(arguments, info, target, options);
                arguments.AddRange(["-max_muxing_queue_size", "4096", "-f", target.Id switch { "mkv" => "matroska", "mov" => "mov", "webm" => "webm", _ => "mp4" }, "file:" + file.Path]);
            }
            else
            {
                arguments.AddRange(["-an", "-f", "null", "-"]);
            }

            double seconds = Math.Max(0.1, info.Length.TotalSeconds);
            isWhole &= Ffmpeg.Run(arguments, done => progress(from + (to - from) * Math.Clamp(done.TotalSeconds / seconds, 0, 1)), stop, logs.Path);
        }

        void AddSound(List<string> arguments, int? bits)
        {
            if (options.RemoveSound)
                return;
            var tracks = bits is null ? info.Sounds : info.Sound is { } first ? [first] : [];
            if (tracks.Count < info.Sounds.Count)
                note = new("There was only room for one of the {0} sound tracks.", info.Sounds.Count) { IsLoss = true };
            int number = 0;
            foreach (var track in tracks)
            {
                bool canCopy = bits is null && options.SoundBitrate is null && !options.ChangesVolume && (target == Formats.Mkv || Holds[target].Sound.Contains(track.Codec))
                    && (target == Formats.Mkv || target == Formats.WebM || options.Goal == VideoGoal.KeepAsIs || track.Codec is "aac" or "mp3");
                arguments.AddRange(["-map", $"0:{track.Index}"]);
                if (canCopy)
                {
                    arguments.AddRange([$"-c:a:{number}", "copy"]);
                    // Sound from before the start would stay in the file, where only players don't find it.
                    if (edit.Start > TimeSpan.Zero && !copies)
                        arguments.AddRange([$"-copypriorss:a:{number}", "0"]);
                }
                else
                {
                    bool surround = !(track.Channels.StartsWith("mono", StringComparison.Ordinal) || track.Channels.StartsWith("stereo", StringComparison.Ordinal)) && bits is null;
                    int kbps = bits is { } few ? few / 1000 : options.SoundBitrate ?? NoMoreThan(track, options.Pick(96, 160, 256) * (surround ? 2 : 1), options);
                    arguments.AddRange([$"-c:a:{number}", target == Formats.WebM ? "libopus" : "aac", $"-b:a:{number}", kbps + "k"]);
                    if (!surround)
                        arguments.AddRange([$"-ac:a:{number}", track.Channels.StartsWith("mono", StringComparison.Ordinal) ? "1" : "2"]);
                    else if (target == Formats.WebM)
                        arguments.AddRange([$"-ac:a:{number}", "2"]);
                    // Sound that stops and starts again, as in screen recordings, stays in time with the picture.
                    arguments.AddRange([$"-filter:a:{number}", Volume(options, track.Rate) + "aresample=async=1:first_pts=0"]);
                }

                number++;
            }
        }

        Message? AddTexts(List<string> arguments)
        {
            var usable = info.Texts.Where(text => target == Formats.Mkv || text.IsText).ToList();
            int number = 0;
            foreach (var text in usable)
            {
                string codec = target == Formats.Mkv ? text.Codec == "mov_text" ? "srt" : "copy" : target == Formats.WebM ? "webvtt" : "mov_text";
                arguments.AddRange(["-map", $"0:{text.Index}", $"-c:s:{number++}", codec]);
            }

            if (target == Formats.Mkv && source.Format == Formats.Mkv)
                arguments.AddRange(["-map", "0:t?", "-c:t", "copy"]); // the fonts of subtitles
            return usable.Count < info.Texts.Count ? new("The subtitles are pictures, and {0} can't hold those.", target.Name) { IsLoss = true } : null;
        }

        void FitInto(long bytes)
        {
            double seconds = info.Length.TotalSeconds;
            if (seconds <= 0)
                throw new ConversionException(Problems.Damaged);
            double bits = bytes * 8 * 0.97 / seconds;
            int level = 0; // for an encoder that does not keep to the bits it gets: how much worse each time
            for (int attempt = 0; attempt < 5; attempt++)
            {
                var fit = Fit.Choose(bits, width, height, options.Fps ?? video.Fps, info.Sound is not null && !options.RemoveSound) ?? throw new ConversionException(VideoTooLong);
                var filters = Filters(video, edit, codecToUse, fit.Width, fit.Height, (fit.Width, fit.Height) != seen, fit.Fps < video.Fps - 0.01 ? fit.Fps : null, drawn);
                string encoder = Software(codecToUse);
                string[] codec = [.. WithoutQuality(Encoder(encoder, video, options)), .. level > 0 ? ["-crf", $"{level}"] : (string[])["-b:v", $"{fit.VideoBits}"]];
                double from = attempt == 0 ? 0 : 0.9 + 0.02 * attempt, to = attempt == 0 ? 0.9 : 0.92 + 0.02 * attempt;
                if (encoder is "libx264" or "libvpx-vp9")
                {
                    Run(codec, filters, fit.SoundBits, 1, from, (from + to) / 2);
                    Run(codec, filters, fit.SoundBits, 2, (from + to) / 2, to);
                }
                else
                {
                    Run(codec, filters, fit.SoundBits, 0, from, to);
                }

                long size = new FileInfo(file.Path).Length;
                if (size <= bytes)
                    return;
                double over = (double)size / bytes;
                if (encoder == "libsvtav1" && level < 63)
                    level = Math.Min(63, Math.Max(level, 35) + 2 + (int)Math.Ceiling(Math.Log2(over) * 6)); // 6 more is about half the size
                else
                    bits *= Math.Min(0.95, 0.97 / over);
            }

            throw new ConversionException(VideoTooLong);
        }
    }

    /// <summary>What has to be done to a video.</summary>
    /// <param name="Copies">Everything stays as it is, and only the file around it is new.</param>
    /// <param name="OnlySmaller">It only makes sense when the result is smaller.</param>
    /// <param name="Seen">How large it is, turned and cut.</param>
    private sealed record Decision(bool Copies, bool OnlySmaller, (int Width, int Height) Seen, int Width, int Height, bool Resized, bool FewerFrames, bool IsTooLarge, bool OnlyNoted);

    private static Decision Decide(Source source, MediaInfo info, Format target, Options options)
    {
        var video = info.Video!;
        var edit = options.Edit;
        // A turned video that is only copied gets a note that says so, which players know from phones.
        bool onlyNoted = edit is { Turn: not 0, Mirror: false, Crop: null } && options.Goal == VideoGoal.KeepAsIs && target.Id is "mp4" or "mov";
        bool isTooLarge = (edit.ChangesLength ? (long)(info.Kbps * 125.0 * info.Length.TotalSeconds) : source.Size) > options.MaxBytes;
        var seen = edit.SizeOf(video.Shown);
        var (width, height) = ShrinkTo(seen, options);
        bool resized = (width, height) != seen, fewerFrames = options.Fps is { } fps && fps < video.Fps - 0.01;
        bool again = source.Format == target;
        bool ordinary = video.Codec == "h264" && video.IsOrdinary;
        // The same kind of file again is only worth it when something about it changes.
        bool onlySmaller = again && (ordinary || target == Formats.WebM || target == Formats.Mkv) && !(options.RemoveLocation || options.RemoveDetails || options.RemoveSound || options.ChangesVolume || options.DrawSubtitles || edit != Edit.None)
            && options.SoundBitrate is null && (options.Codec == VideoCodec.Auto || video.Codec == NameOf(options.Codec));

        // Who wants it as it is doesn't get it in worse just because the format is the same.
        if (onlySmaller && options is { Goal: VideoGoal.KeepAsIs, Quality: not Quality.Small, ExactQuality: null } && !resized && !fewerFrames && !isTooLarge)
            throw new NothingToDoException(NothingToDoException.Already(target));
        if (options.LeaveSame && onlySmaller && options.OnlyChangesFormat)
            throw new NothingToDoException(NothingToDoException.Already(target));

        bool fits = target == Formats.Mkv || Holds[target].Video.Contains(video.Codec);
        bool wanted = options.Codec switch
        {
            VideoCodec.Auto => target == Formats.Mkv || target == Formats.WebM || options.Goal == VideoGoal.KeepAsIs || ordinary,
            var codec => video.Codec == NameOf(codec),
        };
        // A copy can only begin at certain pictures. What was cut out exactly has to be made again, unless speed matters more.
        bool cutsWell = edit.Start == TimeSpan.Zero || options.Goal == VideoGoal.KeepAsIs;
        bool copies = fits && wanted && cutsWell && (!edit.ChangesPicture || onlyNoted) && !options.DrawSubtitles && !resized && !fewerFrames && !isTooLarge && !onlySmaller && options.Quality != Quality.Small && options.ExactQuality is null;
        return new(copies, onlySmaller, seen, width, height, resized, fewerFrames, isTooLarge, onlyNoted);
    }

    /// <summary>How large the picture of a new video will be, and how many of them for a second if that changes.</summary>
    /// <param name="info">With the length that is taken.</param>
    /// <param name="isTooLarge">It has to become smaller than it would by itself.</param>
    internal static (int Width, int Height, double? Fps) Plan(Source source, MediaInfo info, Format target, Options options, bool isTooLarge = false)
    {
        var plan = Decide(source, info, target, options);
        if (plan.Copies)
            return (plan.Seen.Width, plan.Seen.Height, null);
        if ((plan.IsTooLarge || isTooLarge) && options.MaxBytes is { } most && info.Length > TimeSpan.Zero)
        {
            double own = info.Video!.Fps;
            var fit = Fit.Choose(most * 8 * 0.97 / info.Length.TotalSeconds, plan.Width, plan.Height, options.Fps ?? own, info.Sound is not null && !options.RemoveSound) ?? throw new ConversionException(VideoTooLong);
            return (fit.Width, fit.Height, fit.Fps < own - 0.01 ? fit.Fps : null);
        }

        return (plan.Width, plan.Height, plan.FewerFrames ? options.Fps : null);
    }

    /// <summary>Says before all the work that a sound can't get that small.</summary>
    internal static void CheckSmallest(MediaInfo info, Format target, Options options, TimeSpan length)
    {
        if (target.Kind == Kind.Sound && target != Formats.Wav && target != Formats.Flac && target != Formats.Aiff && options.MaxBytes is { } most && info.Kbps * 125.0 * length.TotalSeconds >= most
            && most * 8 * 0.97 / Math.Max(0.1, length.TotalSeconds) / 1000 < (target.Id == "opus" ? 12 : 24))
            throw new ConversionException(SoundTooLong);
    }

    /// <summary>What a video gives up to get small: sharpness and pictures per second, so that what is left still looks good.</summary>
    internal sealed record Fit(int Width, int Height, double Fps, int VideoBits, int SoundBits)
    {
        public static Fit? Choose(double bits, int width, int height, double fps, bool hasSound)
        {
            int sound = !hasSound ? 0 : bits > 1_500_000 ? 128_000 : bits > 600_000 ? 96_000 : bits > 250_000 ? 64_000 : 32_000;
            double video = bits - sound;
            if (video < 40_000)
                return null;
            fps = fps <= 0 ? 30 : fps;
            double kept = Math.Min(fps, video < 250_000 ? 15 : video < 700_000 ? 24 : video < 2_500_000 ? 30 : 60);
            // Below this many bits for a pixel, a smaller sharp picture looks better than a large blurred one.
            const double PerPixel = 0.045;
            double scale = Math.Min(1, Math.Sqrt(video / (PerPixel * kept) / ((double)width * height)));
            scale = Math.Max(scale, Math.Min(1, 240d / Math.Min(width, height)));
            if (scale > 0.92)
                scale = 1;
            return new Fit(Even(width * scale), Even(height * scale), kept, (int)video, sound);
        }
    }

    /// <summary>The short side of a video gets at most this many pixels: 1080p is that for upright ones too.</summary>
    private static (int, int) ShrinkTo((int Width, int Height) size, Options options)
    {
        double scale = options.SideFor(Math.Min(size.Width, size.Height)) is { } wanted && Math.Min(size.Width, size.Height) > wanted ? (double)wanted / Math.Min(size.Width, size.Height) : 1;
        return scale == 1 ? size : (Even(size.Width * scale), Even(size.Height * scale));
    }

    private static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);

    /// <summary>The file, or the part of it that someone wants.</summary>
    internal static string[] Input(Source source, Edit edit) =>
    [
        .. edit.Start > TimeSpan.Zero ? ["-ss", Ffmpeg.Number(edit.Start.TotalSeconds)] : Array.Empty<string>(),
        .. edit.End is { } end ? ["-t", Ffmpeg.Number(Math.Max(0.01, (end - edit.Start).TotalSeconds))] : Array.Empty<string>(),
        "-i", "file:" + source.Path,
    ];

    /// <summary>As loud as streaming services make everything. It works at a high rate, so it has to go back to the one before.</summary>
    private static string Loudness(int rate) => $"loudnorm=I=-16:TP=-1.5:LRA=11,aresample={(rate is > 0 and <= 48000 ? rate : 48000)},";

    /// <summary>What changes how loud it is, with a comma behind it. Nothing when it stays as it is.</summary>
    private static string Volume(Options options, int rate) =>
        (options.EvenVolume ? Loudness(rate) : "") + (options.Louder > 0 ? $"volume={options.Louder}dB,alimiter=limit=0.95:level=0," : "");

    private static string? Filters(VideoStream video, Edit edit, VideoCodec codec, int width, int height, bool resized, double? fps, string? subtitles = null)
    {
        var filters = new List<string>();
        if (video.IsInterlaced)
            filters.Add("bwdif=mode=send_frame:deint=interlaced");
        filters.AddRange(Changes(edit, video.Shown));
        if (fps is { } rate)
            filters.Add("fps=" + Ffmpeg.Number(rate));
        if (resized)
            filters.Add($"scale={width}:{height}:flags=lanczos");
        else if (width % 2 != 0 || height % 2 != 0)
            filters.Add("crop=trunc(iw/2)*2:trunc(ih/2)*2");
        if (video.IsHdr && codec is VideoCodec.H264 or VideoCodec.Vp9)
            filters.Add(ToOrdinaryColors(video));
        // What comes from the middle of a video begins at zero again, but its subtitles don't.
        if (subtitles is not null)
            filters.Add(edit.Start == TimeSpan.Zero ? "subtitles=" + subtitles : FormattableString.Invariant($"setpts=PTS+{edit.Start.TotalSeconds:0.###}/TB,subtitles={subtitles},setpts=PTS-{edit.Start.TotalSeconds:0.###}/TB"));
        return filters.Count == 0 ? null : string.Join(',', filters);
    }

    private static IEnumerable<string> Changes(Edit edit, (int Width, int Height) seen)
    {
        if (edit.Turn != 0)
            yield return edit.Turn switch { 90 => "transpose=clock", 270 => "transpose=cclock", _ => "hflip,vflip" };
        if (edit.Mirror)
            yield return "hflip";
        if (edit.Crop is { } crop)
        {
            var turned = edit.Turned(seen);
            var part = crop.Of(turned.Width, turned.Height);
            yield return $"crop={part.Width}:{part.Height}:{part.X}:{part.Y}:exact=1";
        }
    }

    /// <summary>Whether nothing is made anew, so that it takes as much as before.</summary>
    internal static bool IsCopied(Source source, MediaInfo info, Format target, Options options) => Decide(source, info, target, options).Copies;

    /// <summary>Small pictures of a video as PNGs. <paramref name="to"/> has a %02d for their number, from 1.</summary>
    /// <param name="every">How many for each second. Null for a single one, which is the nearest that can be shown without those before it, so it is there at once.</param>
    internal static void Small(Source source, VideoStream video, TimeSpan from, double? every, int count, int height, string to, CancellationToken stop)
    {
        var filters = Filters(video, Edit.None, VideoCodec.H264, Even((double)height * video.Shown.Width / Math.Max(1, video.Shown.Height)), Even(height), true, every);
        Ffmpeg.Run([.. every is null ? ["-skip_frame", "nokey", "-noaccurate_seek"] : Array.Empty<string>(), "-ss", Ffmpeg.Number(from.TotalSeconds), "-i", "file:" + source.Path, "-map", $"0:{video.Index}", "-vf", filters!, "-frames:v", $"{count}", "-pix_fmt", "rgb24", to], null, stop);
    }

    /// <summary>What makes the pictures of a part of a video for showing them at once, as bytes behind each other.</summary>
    internal static (string[] Arguments, int Width, int Height) Moving(Source source, VideoStream video, TimeSpan from, TimeSpan to, Edit edit, int height, double fps)
    {
        var (wide, high) = edit.SizeOf(video.Shown);
        double scale = Math.Min(1, height / (double)high);
        (wide, high) = (Even(wide * scale), Even(high * scale));
        string filters = Filters(video, edit, VideoCodec.H264, wide, high, true, fps)!;
        return (["-hide_banner", "-loglevel", "error", "-nostdin", "-ss", Ffmpeg.Number(from.TotalSeconds), "-t", Ffmpeg.Number((to - from).TotalSeconds), "-i", "file:" + source.Path, "-map", $"0:{video.Index}", "-an", "-vf", filters, "-pix_fmt", "bgr0", "-f", "rawvideo", "pipe:1"], wide, high);
    }

    /// <summary>One picture of a video as a PNG.</summary>
    internal static void Frame(Source source, VideoStream video, TimeSpan at, Edit edit, string to, CancellationToken stop)
    {
        var (width, height) = edit.SizeOf(video.Shown);
        string? filters = Filters(video, edit, VideoCodec.H264, width, height, video.PixelShape != 1, null);
        string[] Arguments(TimeSpan from) => [.. from > TimeSpan.Zero ? ["-ss", Ffmpeg.Number(from.TotalSeconds)] : Array.Empty<string>(), "-i", "file:" + source.Path, "-map", $"0:{video.Index}", .. filters is null ? [] : new[] { "-vf", filters }, "-frames:v", "1", "-update", "1", "-pix_fmt", "rgb24", to];
        Ffmpeg.Run(Arguments(at), null, stop);
        // Behind the last picture there is none.
        if (!File.Exists(to))
            Ffmpeg.Run(Arguments(at > TimeSpan.FromSeconds(1) ? at - TimeSpan.FromSeconds(1) : TimeSpan.Zero), null, stop);
        if (!File.Exists(to))
            throw new ConversionException(Problems.Damaged);
    }

    /// <summary>
    /// HDR shown as if it were ordinary video is grey and flat. This works with light instead of with numbers: white paper
    /// in HDR (203 nits) becomes white paper, and only what is brighter gets pressed together.
    /// </summary>
    private static string ToOrdinaryColors(VideoStream video)
    {
        string light = video.Colors.Contains("arib-std-b67", StringComparison.Ordinal) ? "arib-std-b67" : "smpte2084";
        string range = video.Colors.StartsWith("pc", StringComparison.Ordinal) ? "full" : "limited";
        return $"zscale=tin={light}:min=bt2020nc:pin=bt2020:rin={range}:t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=mobius:param=0.6:desat=0:peak=5,zscale=t=bt709:m=bt709:r=limited,format=yuv420p";
    }

    private static string NameOf(VideoCodec codec) => codec switch { VideoCodec.H265 => "hevc", VideoCodec.Av1 => "av1", VideoCodec.Vp9 => "vp9", _ => "h264" };

    private static string Software(VideoCodec codec) => codec switch { VideoCodec.H265 => "libx265", VideoCodec.Av1 => Ffmpeg.Has("libsvtav1") ? "libsvtav1" : "libaom-av1", VideoCodec.Vp9 => "libvpx-vp9", _ => "libx264" };

    private static string[] WithoutQuality(string[] encoder)
    {
        var kept = new List<string>();
        for (int i = 0; i < encoder.Length; i += 2)
            if (encoder[i] is not ("-crf" or "-b:v" or "-maxrate" or "-bufsize"))
                kept.AddRange([encoder[i], encoder[i + 1]]);
        return [.. kept];
    }

    private static int KbpsOf(MediaInfo info, VideoStream video) => video.Kbps > 0 ? video.Kbps : Math.Max(0, info.Kbps - info.Sounds.Sum(sound => sound.Kbps));

    /// <summary>The most kbit that a second of the new video takes in the long run. 0 when there is no such limit.</summary>
    /// <remarks>Encoding again adds nothing, so the result needs hardly more than the original did. Older kinds need more for the same.</remarks>
    private static int Most(VideoStream video, bool isH264, Options options, int kbps) =>
        options.Quality == Quality.Best || options.ExactQuality is not null || kbps <= 0 ? 0 : (int)Math.Max(300, kbps * (isH264 && video.Codec is ("hevc" or "vp9" or "av1") ? 1.7 : 1.1));

    /// <summary>The most that a whole video can become, with its sound. Null when there is no such limit.</summary>
    /// <remarks>A short part can take more, because the encoder may save up for two seconds and spend that at once.</remarks>
    internal static long? MostBytes(MediaInfo info, Format target, Options options, TimeSpan length) =>
        target.Kind == Kind.Video && info.Video is { } video && Most(video, CodecFor(target, options) == VideoCodec.H264, options, KbpsOf(info, video)) is > 0 and var most
            ? (long)((most * (length.TotalSeconds + 2) + info.Sounds.Sum(sound => Math.Max(sound.Kbps, 320)) * length.TotalSeconds) * 125)
            : null;

    /// <summary>Pairs of an option and its value.</summary>
    /// <param name="kbps">How much the original uses, if that is known.</param>
    private static string[] Encoder(string name, VideoStream video, Options options, int kbps = 0)
    {
        int most = Most(video, name.Contains("264", StringComparison.Ordinal), options, kbps);
        string[] cap = most == 0 ? [] : ["-maxrate", $"{most}k", "-bufsize", $"{most * 2}k"];
        // 1 to 100 is what people know. Encoders count the other way around, and only the middle of that is of any use.
        int Level(int small, int good, int best) => options.ExactQuality is { } exact ? (int)Math.Round(45 - Math.Clamp(exact, 1, 100) * 0.30) : options.Pick(small, good, best);
        bool keepsHdr = video.IsHdr && (name.Contains("265", StringComparison.Ordinal) || name.Contains("hevc", StringComparison.Ordinal) || name.Contains("av1", StringComparison.Ordinal));
        string pixels = keepsHdr ? name.StartsWith("lib", StringComparison.Ordinal) ? "yuv420p10le" : "p010le" : "yuv420p";
        string[] codec = name switch
        {
            "libx264" => ["-preset", "medium", "-crf", $"{Level(26, 20, 16)}", .. cap, "-profile:v", "high"],
            "libx265" => ["-preset", "fast", "-crf", $"{Level(28, 23, 18)}", .. cap, "-tag:v", "hvc1", "-x265-params", "log-level=error"],
            "libvpx-vp9" => ["-crf", $"{Level(37, 31, 24)}", "-b:v", most == 0 ? "0" : $"{most}k", "-row-mt", "1", "-deadline", "good", "-cpu-used", "4", "-tile-columns", "2"],
            "libsvtav1" => ["-preset", "7", "-crf", $"{Level(40, 32, 24)}", .. cap],
            "libaom-av1" => ["-crf", $"{Level(38, 30, 23)}", "-b:v", most == 0 ? "0" : $"{most}k", "-row-mt", "1", "-cpu-used", "6", "-tiles", "2x2"],
            _ when name.EndsWith("nvenc", StringComparison.Ordinal) => ["-preset", "p5", "-rc", "vbr", "-cq", $"{Level(29, 23, 19)}", "-b:v", "0", .. cap],
            _ when name.EndsWith("qsv", StringComparison.Ordinal) => ["-preset", "slower", "-global_quality", $"{Level(28, 22, 18)}", .. cap],
            _ when name.EndsWith("amf", StringComparison.Ordinal) => ["-quality", "quality", "-rc", "cqp", "-qp_i", $"{Level(27, 21, 17)}", "-qp_p", $"{Level(29, 23, 19)}"],
            // Macs with an Intel processor know no quality here, only a bitrate.
            _ => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64
                ? ["-q:v", $"{options.ExactQuality ?? options.Pick(45, 62, 75)}"]
                : ["-b:v", $"{(long)(video.Width * (double)video.Height * Math.Max(24, video.Fps) * 0.1)}"],
        };
        string[] tag = name.StartsWith("hevc", StringComparison.Ordinal) ? ["-tag:v", "hvc1"] : [];
        string[] colors = keepsHdr
            ? ["-color_primaries", "bt2020", "-color_trc", video.Colors.Contains("smpte2084", StringComparison.Ordinal) ? "smpte2084" : "arib-std-b67", "-colorspace", "bt2020nc"]
            : video.IsHdr ? ["-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709"] : [];
        return ["-c:v", name, .. codec, .. tag, "-pix_fmt", pixels, .. colors];
    }

    /// <summary>What is written in the file: when and where it was recorded, and with what. FFmpeg leaves out the date by itself, and what iPhones write.</summary>
    /// <param name="info">Of the original, or of the first one that others are joined to.</param>
    private static void AddDetails(List<string> arguments, MediaInfo info, Format target, Options options)
    {
        const string Apple = "com.apple.quicktime.";
        bool isMp4 = target.Id is "mp4" or "mov" or "m4a", appleToo = false;
        if (options.RemoveDetails)
        {
            arguments.AddRange(["-map_metadata", "-1"]);
        }
        else
        {
            if (info.Taken is { } taken && (isMp4 || target.Kind == Kind.Video))
                arguments.AddRange(["-metadata", "creation_time=" + taken]);
            var ofApple = info.Details.Where(detail => detail.Key.StartsWith(Apple, StringComparison.OrdinalIgnoreCase)).ToList();
            // Then all of it is written the way that iPhones do, in which nothing else finds a title.
            appleToo = isMp4 && target.Kind == Kind.Video && ofApple.Count > 0 && !info.Details.ContainsKey("title");
            foreach (var (name, value) in ofApple)
                arguments.AddRange(["-metadata", $"{name}={value}"]);
            if (appleToo)
                arguments.AddRange(["-metadata", "major_brand=", "-metadata", "minor_version=", "-metadata", "compatible_brands="]);
            if (options.RemoveLocation)
            {
                foreach (var place in info.Details.Keys.Where(IsPlace).Concat(["location", "location-eng", "xyz"]).Distinct())
                    arguments.AddRange(["-metadata", place + "="]);
            }
            else if ((isMp4 || target.Kind == Kind.Video) && !info.Details.ContainsKey("location") && info.Details.GetValueOrDefault(Apple + "location.ISO6709") is { } where)
            {
                arguments.AddRange(["-metadata", "location=" + where]); // where everything else looks for it
            }
        }

        if (isMp4)
            arguments.AddRange(["-movflags", appleToo ? "+faststart+use_metadata_tags" : "+faststart"]);

        static bool IsPlace(string name) => name.Contains("location", StringComparison.OrdinalIgnoreCase) || name.Contains("xyz", StringComparison.OrdinalIgnoreCase) || name.Contains("gps", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether everything arrived. FFmpeg says that all is well when a broken file ends early.</summary>
    private static Message? Check(string path, MediaInfo original, CancellationToken stop)
    {
        var made = MediaInfo.Read(path, stop);
        if (made.Video is null && made.Sound is null)
            throw new ConversionException(Problems.Damaged);
        return made.Length.TotalSeconds < original.Length.TotalSeconds * 0.95 - 0.4
            ? new("Only the first {0} could be read. The rest of the file is damaged.", made.Length.ToString(made.Length.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture)) { IsLoss = true }
            : null;
    }

    // GIF

    /// <summary>A GIF as large as the video would be hundreds of megabytes, so it gets smaller unless someone says how large it should be.</summary>
    internal static (int Height, int Fps) UsualGif(Options options) => (options.Pick(320, 480, 720), options.Pick(10, 15, 25));

    private static (string[], Message?) ConvertToGif(Source source, MediaInfo info, Options options, Action<double> progress, CancellationToken stop)
    {
        var video = info.Video!;
        if (video.DolbyProfile == 5)
            throw new ConversionException(OnlyCopies);
        var (usualHeight, usualFps) = UsualGif(options);
        double fps = Math.Min(options.Fps ?? usualFps, Math.Min(50, video.Fps > 0 ? video.Fps : 50));
        // A GIF has only square pixels.
        bool lies = (Math.Abs(video.Rotation) + options.Edit.Turn) % 180 == 90;
        var seen = options.Edit.SizeOf(video.Shown);
        var (width, height) = (seen.Width * (lies ? 1 : video.PixelShape), seen.Height * (lies ? video.PixelShape : 1));
        double wanted = options.SideFor(Math.Min(width, height)) ?? usualHeight;
        double scale = Math.Min(1, wanted / Math.Min(width, height));
        using var file = new SafeFile(Conversion.FolderOf(source, options), Formats.Gif.Extension);
        using var folder = new TemporaryFolder();
        double seconds = Math.Max(0.1, info.Length.TotalSeconds);
        bool isWhole = true;
        for (int attempt = 0; ; attempt++)
        {
            // Two steps instead of one: in one, FFmpeg would keep the whole video in memory.
            var filters = Filters(video, options.Edit, VideoCodec.H264, Even(width * scale), Even(height * scale), true, fps);
            string[] input = Input(source, options.Edit);
            double share = attempt == 0 ? 0.9 : 0, start = attempt == 0 ? 0 : 0.9;
            Ffmpeg.Run([.. input, "-map", $"0:{video.Index}", "-vf", filters + ",palettegen=stats_mode=diff", "-update", "1", "-frames:v", "1", "palette.png"], done => progress(start + share * 0.4 * done.TotalSeconds / seconds), stop, folder.Path);
            isWhole &= Ffmpeg.Run([.. input, "-i", "palette.png", "-filter_complex", $"[0:{video.Index}]{filters}[v];[v][1:v]paletteuse=dither=sierra2_4a:diff_mode=rectangle", "-an", "-f", "gif", "file:" + file.Path], done => progress(start + share * (0.4 + 0.6 * done.TotalSeconds / seconds)), stop, folder.Path);
            long size = new FileInfo(file.Path).Length;
            if (options.MaxBytes is not { } limit || size <= limit)
                break;
            double fits = (double)limit / size;
            // Fewer pictures first: what is in them stays readable.
            if (fps > 10)
            {
                double slower = Math.Max(10, fps * Math.Max(0.5, fits));
                fits *= fps / slower;
                fps = slower;
            }

            scale *= Math.Min(1, Math.Sqrt(fits) * 0.95);
            if (attempt == 5 || scale * Math.Min(width, height) < 80)
                throw new ConversionException(VideoTooLong);
        }

        return ([file.Keep(source, options, Formats.Gif.Extension, stop)], isWhole ? null : Problems.PartsDamaged);
    }

    /// <summary>A GIF, WebP or PNG that moves becomes a video, or a PNG another kind of moving picture.</summary>
    public static (string[], Message?) ConvertAnimation(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        try
        {
            using var folder = new TemporaryFolder();
            using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
            string[] input, length = [];
            string rhythm = "";
            int width, height;
            if (source.Format == Formats.Png)
            {
                var video = MediaInfo.Read(source.Path, stop).Video ?? throw new ConversionException(Problems.Damaged);
                (width, height) = (video.Width, video.Height);
                input = ["-i", "file:" + source.Path];
                var shape = options.Edit.SizeOf((width, height));
                rhythm = string.Concat(Changes(options.Edit, (width, height)).Select(filter => filter + ","));
                (width, height) = shape;
            }
            else
            {
                using var frames = Images.ReadFrames(source, options with { MaxPixels = null, Share = null });
                (width, height) = ((int)frames[0].Width, (int)frames[0].Height);
                var list = new StringBuilder("ffconcat version 1.0\n");
                // Browsers show pictures without a time for a tenth of a second.
                double[] times = [.. frames.Select(frame => frame.AnimationDelay <= 1 ? 0.1 : frame.AnimationDelay / (double)Math.Max(1, frame.AnimationTicksPerSecond))];
                for (int i = 0; i < frames.Count; i++)
                {
                    stop.ThrowIfCancellationRequested();
                    frames[i].Quality = 10;
                    frames[i].Write(Path.Combine(folder.Path, $"{i:00000}.png"), MagickFormat.Png32);
                    list.Append(CultureInfo.InvariantCulture, $"file {i:00000}.png\noption framerate 1000\nduration {times[i]:0.####}\n");
                    progress(0.4 * i / frames.Count);
                }

                list.Append(CultureInfo.InvariantCulture, $"file {frames.Count - 1:00000}.png\noption framerate 1000\n");
                File.WriteAllText(Path.Combine(folder.Path, "frames.txt"), list.ToString());
                input = ["-f", "concat", "-safe", "0", "-i", "frames.txt"];
                rhythm = $"fps={Ffmpeg.Number(RhythmOf(times))},";
                length = ["-t", Ffmpeg.Number(times.Sum())];
            }

            for (int attempt = 0; ; attempt++)
            {
                var (w, h) = options.SideFor(Math.Max(width, height)) is { } side && Math.Max(width, height) > side ? (width * side / Math.Max(width, height), height * side / Math.Max(width, height)) : (width, height);
                double shrink = Math.Pow(0.75, attempt);
                string size = $"{rhythm}scale={Even(w * shrink)}:{Even(h * shrink)}:flags=lanczos";
                int quality = 20 + attempt * 4;
                string[] arguments = target.Id switch
                {
                    "mp4" or "mov" => ["-filter_complex", $"[0:v]{size},format=rgba,split[a][b];[a]drawbox=color=white:t=fill:replace=1[c];[c][b]overlay=format=auto,format=yuv420p", "-c:v", "libx264", "-crf", $"{quality}", "-preset", "medium", "-movflags", "+faststart", "-f", target.Id],
                    "mkv" => ["-vf", size, "-c:v", "libx264", "-crf", $"{quality}", "-pix_fmt", "yuv420p", "-f", "matroska"],
                    // Without VP9 there is only AV1, and that can't be see-through.
                    "webm" when !Ffmpeg.Has("libvpx-vp9") => ["-filter_complex", $"[0:v]{size},format=rgba,split[a][b];[a]drawbox=color=white:t=fill:replace=1[c];[c][b]overlay=format=auto,format=yuv420p", "-c:v", "libsvtav1", "-preset", "7", "-crf", $"{quality + 10}", "-f", "webm"],
                    "webm" => ["-vf", size, "-c:v", "libvpx-vp9", "-crf", $"{quality + 8}", "-b:v", "0", "-pix_fmt", "yuva420p", "-auto-alt-ref", "0", "-f", "webm"],
                    "gif" => ["-filter_complex", $"[0:v]{size},split[a][b];[a]palettegen[p];[b][p]paletteuse", "-loop", "0", "-f", "gif"],
                    _ => ["-vf", size, "-c:v", "libwebp_anim", "-quality", $"{options.ExactQuality ?? options.Pick(60, 80, 92) - attempt * 6}", "-loop", "0", "-f", "webp"],
                };
                Ffmpeg.Run([.. input, "-an", "-fps_mode", length.Length > 0 ? "cfr" : "vfr", .. length, .. arguments, "file:" + file.Path], null, stop, folder.Path);
                progress(0.95);
                if (options.MaxBytes is not { } limit || new FileInfo(file.Path).Length <= limit)
                    break;
                if (attempt == 7)
                    throw new ConversionException(Problems.TooSmall);
            }

            return ([file.Keep(source, options, target.Extension, stop)], null);
        }
        catch (FfmpegException ex)
        {
            throw new ConversionException(ex.Explain(), ex);
        }
    }

    /// <summary>
    /// Pictures per second, so that each of an animation is shown as long as it should be. A video whose pictures come
    /// evenly plays everywhere, and one that is the same as the one before takes hardly any room.
    /// </summary>
    internal static double RhythmOf(double[] times)
    {
        double least = times.Min(), step = times.Where(time => time < least + 0.0025).Average();
        for (int parts = 1; step / parts >= 0.0195 || parts == 1; parts++)
        {
            double each = step / parts, at = 0;
            if (!Array.TrueForAll(times, time => Math.Abs((at += time) / each - Math.Round(at / each)) * each < 0.004))
                continue;
            double rate = 1 / each;
            while (rate < 10)
                rate *= 2;
            return Math.Min(100, rate);
        }

        return 50;
    }

    // Sound

    private static (string[], Message?) ConvertSound(Source source, MediaInfo info, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        var sound = info.Sound ?? throw new ConversionException("There is no sound in this file.");
        long? limit = options.MaxBytes;
        bool lossless = target == Formats.Wav || target == Formats.Flac || target == Formats.Aiff;
        bool again = source.Format == target;
        string held = target.Id switch { "mp3" => "mp3", "m4a" => "aac", "opus" => "opus", "ogg" => "vorbis", "flac" => "flac", _ => "" };
        double seconds = Math.Max(0.1, info.Length.TotalSeconds);
        bool plain = options is { SoundBitrate: null, ExactQuality: null, Quality: Quality.Good, ChangesVolume: false } && !(again && !options.RemoveDetails && !options.Edit.ChangesLength);
        using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
        bool isMono = sound.Channels.StartsWith("mono", StringComparison.Ordinal), isWhole = true;
        double shrink = 1;
        for (int attempt = 0; ; attempt++)
        {
            List<string> arguments = [.. Input(source, options.Edit), "-map", $"0:{sound.Index}"];
            var filters = new List<string>();
            if (info.Cover is { } cover && info.CoverCodec is "mjpeg" or "png" && !options.RemoveDetails && target.Id is "mp3" or "m4a" or "flac" && info.Cover is not null)
                arguments.AddRange(["-map", $"0:{info.Cover}", "-c:v", "copy", "-disposition:v:0", "attached_pic"]);
            bool copies = held == sound.Codec && plain && (limit is null || info.Kbps * 125 * seconds < limit) && attempt == 0;
            if (copies)
            {
                arguments.AddRange(["-c:a", "copy"]);
                if (options.Edit.Start > TimeSpan.Zero)
                    arguments.AddRange(["-copypriorss", "0"]);
            }
            else if (lossless)
            {
                bool deep = sound.HasMoreThan16Bits;
                arguments.AddRange(target.Id switch
                {
                    "wav" => ["-c:a", deep ? "pcm_s24le" : "pcm_s16le", "-rf64", "auto"],
                    "aiff" => ["-c:a", deep ? "pcm_s24be" : "pcm_s16be", "-write_id3v2", "1"],
                    _ => ["-c:a", "flac", "-sample_fmt", deep ? "s32" : "s16", "-compression_level", "8"],
                });
            }
            else
            {
                int kbps = options.SoundBitrate ?? (options.ExactQuality is { } exact ? 32 + exact * 288 / 100 : NoMoreThan(sound, target.Id == "opus" ? options.Pick(64, 128, 192) : options.Pick(128, 192, 320), options));
                if (limit is { } most)
                {
                    int room = (int)(Math.Min(kbps, most * 8 * 0.97 / seconds / 1000) * shrink);
                    if (room < Math.Min(kbps, target.Id == "opus" ? 12 : 24))
                        throw new ConversionException(SoundTooLong);
                    kbps = target.Id == "mp3" ? Steps.Last(step => step <= Math.Max(24, room)) : room;
                }

                arguments.AddRange(target.Id switch
                {
                    "mp3" => ["-c:a", "libmp3lame", "-b:a", kbps + "k"],
                    "m4a" => ["-c:a", "aac", "-b:a", kbps + "k"],
                    "opus" => ["-c:a", "libopus", "-b:a", kbps + "k"],
                    _ => ["-c:a", "libvorbis", "-q:a", Ffmpeg.Number(VorbisQuality(isMono ? kbps * 2 : kbps))],
                });
                if (target == Formats.Mp3 || limit is not null)
                    arguments.AddRange(["-ac", isMono || kbps < 48 ? "1" : "2"]);
                else if (target == Formats.Opus && !isMono && !sound.Channels.StartsWith("stereo", StringComparison.Ordinal))
                    filters.Add("aformat=channel_layouts=mono|stereo|3.0|quad|5.0|5.1|6.1|7.1"); // it knows speakers behind, but not beside
                if (kbps < 48 && target != Formats.Opus)
                    arguments.AddRange(["-ar", "22050"]);
                else if (target != Formats.Opus && sound.Rate > 48000)
                    arguments.AddRange(["-ar", "48000"]);
            }

            if (options.ChangesVolume)
                filters.Insert(0, Volume(options, sound.Rate).TrimEnd(','));
            if (filters.Count > 0)
                arguments.AddRange(["-af", string.Join(',', filters)]);
            if (target == Formats.Mp3)
                arguments.AddRange(["-id3v2_version", "3", "-write_id3v1", "1"]);
            AddDetails(arguments, info, target, options);
            arguments.AddRange(["-f", target.Id switch { "m4a" => "ipod", "ogg" => "ogg", "opus" => "opus", _ => target.Id }, "file:" + file.Path]);
            isWhole &= Ffmpeg.Run(arguments, done => progress(Math.Clamp(done.TotalSeconds / seconds, 0, 1)), stop);
            long size = new FileInfo(file.Path).Length;
            if (limit is null || size <= limit)
                break;
            if (lossless)
                throw new ConversionException(new("{0} keeps everything, so it can't get smaller. Choose MP3 or Opus.", target.Name));
            shrink *= Math.Min(0.95, 0.98 * limit.Value / size);
            if (attempt == 4)
                throw new ConversionException(SoundTooLong);
        }

        if (again && options is { RemoveDetails: false, RemoveLocation: false, ChangesVolume: false } && options.Edit == Edit.None && new FileInfo(file.Path).Length >= source.Size)
            throw NothingToDoException.NotSmaller(source, options);
        var note = Check(file.Path, info, stop) ?? (isWhole ? null : Problems.PartsDamaged);
        return ([file.Keep(source, options, target.Extension, stop)], note);
    }

    /// <summary>Vorbis takes a bitrate only at some sample rates, but a quality from -1 to 10 always. In stereo, this is about the same.</summary>
    private static double VorbisQuality(int kbps) => Math.Clamp(kbps <= 128 ? (kbps - 64) / 16.0 : kbps <= 256 ? kbps / 32.0 : 8 + (kbps - 256) / 64.0, -1, 10);

    /// <summary>What the original has lost does not come back with more kilobits.</summary>
    private static int NoMoreThan(SoundStream original, int kbps, Options options) =>
        options.Quality == Quality.Best || original.Kbps <= 0 || original.Codec.StartsWith("pcm", StringComparison.Ordinal) || original.Codec is "flac" or "alac" or "ape" or "wavpack" or "truehd" ? kbps
            : Math.Min(kbps, Steps.FirstOrDefault(step => step >= Math.Max(96, original.Kbps), 320));

    /// <summary>The bitrates that an MP3 can have.</summary>
    private static readonly int[] Steps = [24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];

    // Subtitles

    public static (string[], Message?) ConvertSubtitles(Source source, Format target, Options options, CancellationToken stop)
    {
        using var folder = new TemporaryFolder();
        string text = Path.Combine(folder.Path, "in" + source.Format.Extension);
        File.WriteAllText(text, Texts.Read(source.Path, out var note), new UTF8Encoding(false));
        using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
        try
        {
            Ffmpeg.Run(["-i", "file:" + text, "-f", target.Id switch { "vtt" => "webvtt", _ => target.Id }, "file:" + file.Path], null, stop);
        }
        catch (FfmpegException ex)
        {
            throw new ConversionException(ex.Explain(), ex);
        }

        if (new FileInfo(file.Path).Length < 12)
            throw new ConversionException(Problems.Damaged);
        Images.CheckSize(new FileInfo(file.Path).Length, options);
        return ([file.Keep(source, options, target.Extension, stop)], note);
    }
}

/// <summary>A folder that is gone when it is not needed anymore.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    /// <summary>The number tells the next start whether the one who made it still runs.</summary>
    public string Path { get; } = Directory.CreateTempSubdirectory($"oddconverter-{Environment.ProcessId}-").FullName;

    public void Dispose() => SafeFile.Delete(Path);
}
