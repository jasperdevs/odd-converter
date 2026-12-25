using System.Globalization;
using System.Text;

namespace OddConverter.Engine;

/// <summary>Several videos or sounds become one, in their order.</summary>
internal static partial class Media
{
    /// <param name="Info">With the length that is taken of it.</param>
    internal sealed record Part(Job Job, MediaInfo Info)
    {
        public Edit Edit => Job.Options.Edit;
        public double Seconds => Info.Length.TotalSeconds;
        public (int Width, int Height) Size => Edit.SizeOf(Info.Video!.Shown);
    }

    /// <summary>What is in a file that becomes a part of another, or why it can't.</summary>
    internal static Part ReadPart(Job job, CancellationToken stop)
    {
        try
        {
            var info = MediaInfo.Read(job.Source.Path, stop);
            if (info.Length <= TimeSpan.Zero)
                info = info with { Length = Ffmpeg.Measure(job.Source.Path, stop) };
            if (job.Target.Kind == Kind.Video && info.Video is null)
                throw new ConversionException("There is only sound in this file, and no picture.");
            if (job.Target.Kind == Kind.Sound && info.Sound is null)
                throw new ConversionException("There is no sound in this file.");
            if (info.Video?.DolbyProfile == 5)
                throw new ConversionException(OnlyCopies);
            return new(job, info with { Length = job.Options.Edit.LengthOf(info.Length) });
        }
        catch (FfmpegException ex)
        {
            throw new ConversionException(ex.Explain(), ex);
        }
    }

    /// <summary>
    /// The new video is as large as the largest of them, so that none loses anything, and has as many pictures a second as the
    /// one that has most. A film behind a small clip would be as small as the clip otherwise.
    /// </summary>
    internal static (int Width, int Height, double Fps) WholeOf(IReadOnlyList<Part> parts, Options options)
    {
        var (width, height) = ShrinkTo(parts.MaxBy(part => (long)part.Size.Width * part.Size.Height)!.Size, options);
        double fps = parts.Max(part => part.Info.Video!.Fps is > 0 and <= 120 and var own ? own : 0);
        return (Even(width), Even(height), Math.Min(options.Fps ?? 1000, fps > 0 ? fps : 30));
    }

    /// <summary>Makes a few moments of what is joined, exactly as the whole will be, to know how large that gets.</summary>
    internal static void JoinMoments(IReadOnlyList<Part> parts, List<Part> moments, Format target, Options options, string path, string folder, CancellationToken stop)
    {
        if (target.Kind == Kind.Sound)
            JoinSounds(moments, target, options, path, folder, _ => { }, stop, KbpsOf(parts, target, options));
        else
            JoinVideos(moments, target, options, path, folder, _ => { }, stop, WholeOf(parts, options));
    }

    /// <param name="failed">For one that can't be read. The others go on without it.</param>
    public static void Join(IReadOnlyList<Job> jobs, Action<Job> start, Action<Job, Exception> failed, Action<double> progress, Action<Job, string[], Message?> done, CancellationToken stop)
    {
        var target = jobs[0].Target;
        var options = jobs[0].Options;
        var parts = new List<Part>();
        foreach (var job in jobs)
        {
            stop.ThrowIfCancellationRequested();
            start(job);
            try
            {
                parts.Add(ReadPart(job, stop));
            }
            catch (ConversionException ex)
            {
                failed(job, ex);
            }
        }

        if (parts.Count == 0)
            return;
        var (folder, name) = PdfWriter.PlaceFor(jobs);
        using var file = new SafeFile(folder, target.Extension);
        using var work = new TemporaryFolder();
        try
        {
            if (!TryChain(parts, target, options, file.Path, work.Path, progress, stop))
            {
                if (target.Kind == Kind.Sound)
                    JoinSounds(parts, target, options, file.Path, work.Path, progress, stop, KbpsOf(parts, target, options));
                else
                    JoinVideos(parts, target, options, file.Path, work.Path, progress, stop, WholeOf(parts, options));
            }
        }
        catch (FfmpegException ex)
        {
            throw new ConversionException(ex.Explain(), ex);
        }

        var whole = parts[0].Info with { Length = TimeSpan.FromSeconds(parts.Sum(part => part.Seconds)) };
        var note = Check(file.Path, whole, stop);
        string kept = file.Keep(name, options.FileName is { } own ? Path.GetExtension(own) : target.Extension, stop: stop, replace: options.Replace);
        for (int i = 0; i < parts.Count; i++)
            done(parts[i].Job, [kept], note ?? (jobs.Count == 1 ? null : new Message("Part {0}", i + 1)));
    }

    /// <summary>Files that were made alike, such as the parts of one long recording, go behind each other as they are.</summary>
    internal static bool AreAlike(List<Part> parts, Format target, Options options)
    {
        if (options is not { Quality: Quality.Good, ExactQuality: null, KeepsSize: true, Fps: null, SoundBitrate: null, ChangesVolume: false, MaxBytes: null } || parts.Exists(part => part.Edit != Edit.None))
            return false;
        var first = parts[0].Info;
        bool sameSound = parts.TrueForAll(part => (part.Info.Sound?.Codec, part.Info.Sound?.Rate, part.Info.Sound?.Channels, part.Info.Sounds.Count) == (first.Sound?.Codec, first.Sound?.Rate, first.Sound?.Channels, first.Sounds.Count));
        bool fits = target.Kind == Kind.Sound
            ? target.Id switch { "mp3" => "mp3", "m4a" => "aac", "flac" => "flac", _ => "" } == first.Sound!.Codec && parts.TrueForAll(part => part.Job.Source.Format == target)
            : parts.TrueForAll(part => part.Job.Source.Format == parts[0].Job.Source.Format && Alike(part.Info.Video!, first.Video!)) && Decide(parts[0].Job.Source, first, target, options with { Join = false, RemoveDetails = true }).Copies
                && (first.Sound is null || options.RemoveSound || target == Formats.Mkv || Holds[target].Sound.Contains(first.Sound.Codec) && first.Sound.Codec is "aac" or "mp3" or "opus" or "vorbis");
        return sameSound && fits;
    }

    private static bool TryChain(List<Part> parts, Format target, Options options, string path, string folder, Action<double> progress, CancellationToken stop)
    {
        if (!AreAlike(parts, target, options))
            return false;
        var first = parts[0].Info;
        var list = new StringBuilder("ffconcat version 1.0\n");
        foreach (var part in parts)
            list.Append(CultureInfo.InvariantCulture, $"file 'file:{part.Job.Source.Path.Replace("'", @"'\''", StringComparison.Ordinal)}'\n");
        File.WriteAllText(Path.Combine(folder, "parts.txt"), list.ToString());
        double seconds = parts.Sum(part => part.Seconds);
        List<string> arguments = ["-f", "concat", "-safe", "0", "-i", "parts.txt"];
        if (target.Kind == Kind.Video)
            arguments.AddRange(["-map", "0:v:0", "-c", "copy", .. first.Video!.Codec == "hevc" && target != Formats.Mkv ? ["-tag:v", "hvc1"] : Array.Empty<string>()]);
        if (first.Sound is not null && !(options.RemoveSound && target.Kind == Kind.Video))
            arguments.AddRange(["-map", "0:a:0", "-c:a", "copy"]);
        AddEnd(arguments, first, target, options, path);
        Ffmpeg.Run(arguments, at => progress(Math.Min(0.98, at.TotalSeconds / seconds)), stop, folder);
        // Some that look alike are not. Then what comes out is too short or too long, and it is made anew.
        return Math.Abs(MediaInfo.Read(path, stop).Length.TotalSeconds - seconds) < 0.5 + parts.Count * 0.15;
    }

    private static bool Alike(VideoStream one, VideoStream other) =>
        (one.Codec, one.Pixels, one.Colors, one.Width, one.Height, one.Rotation, one.PixelShape) == (other.Codec, other.Pixels, other.Colors, other.Width, other.Height, other.Rotation, other.PixelShape) && Math.Abs(one.Fps - other.Fps) < 0.02;

    private static void AddEnd(List<string> arguments, MediaInfo first, Format target, Options options, string path)
    {
        AddDetails(arguments, first, target, options);
        arguments.AddRange(["-max_muxing_queue_size", "4096", "-f", target.Id switch { "mkv" => "matroska", "m4a" => "ipod", _ => target.Id }, "file:" + path]);
    }

    private const string AlikeSound = "aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,asetpts=PTS-STARTPTS";

    private static bool IsLossless(Format target) => target == Formats.Wav || target == Formats.Flac || target == Formats.Aiff;

    private static int KbpsOf(IReadOnlyList<Part> parts, Format target, Options options) =>
        options.SoundBitrate ?? (options.ExactQuality is { } exact ? 32 + exact * 288 / 100 : parts.Max(part => NoMoreThan(part.Info.Sound!, target.Id == "opus" ? options.Pick(64, 128, 192) : options.Pick(128, 192, 320), options)));

    private static void JoinSounds(List<Part> parts, Format target, Options options, string path, string folder, Action<double> progress, CancellationToken stop, int kbps)
    {
        double seconds = parts.Sum(part => part.Seconds);
        bool lossless = IsLossless(target);
        double shrink = 1;
        for (int attempt = 0; ; attempt++)
        {
            int now = kbps;
            if (options.MaxBytes is { } most && !lossless)
            {
                int room = (int)(Math.Min(kbps, most * 8 * 0.97 / seconds / 1000) * shrink);
                if (room < 24)
                    throw new ConversionException(SoundTooLong);
                now = target.Id == "mp3" ? Steps.Last(step => step <= room) : room;
            }

            string graph = string.Concat(parts.Select((part, i) => $"[{i}:{part.Info.Sound!.Index}]{Volume(options, 48000)}{AlikeSound}[s{i}];")) + string.Concat(parts.Select((_, i) => $"[s{i}]")) + $"concat=n={parts.Count}:v=0:a=1[a]";
            List<string> arguments = [.. parts.SelectMany(part => Input(part.Job.Source, part.Edit)), "-filter_complex", graph, "-map", "[a]"];
            bool deep = parts.Exists(part => part.Info.Sound!.HasMoreThan16Bits);
            arguments.AddRange(target.Id switch
            {
                "wav" => ["-c:a", deep ? "pcm_s24le" : "pcm_s16le", "-rf64", "auto"],
                "aiff" => ["-c:a", deep ? "pcm_s24be" : "pcm_s16be"],
                "flac" => ["-c:a", "flac", "-sample_fmt", deep ? "s32" : "s16"],
                "mp3" => ["-c:a", "libmp3lame", "-b:a", now + "k", "-id3v2_version", "3"],
                "m4a" => ["-c:a", "aac", "-b:a", now + "k"],
                "opus" => ["-c:a", "libopus", "-b:a", now + "k"],
                _ => ["-c:a", "libvorbis", "-q:a", Ffmpeg.Number(VorbisQuality(now))],
            });
            AddEnd(arguments, parts[0].Info, target, options, path);
            Ffmpeg.Run(arguments, at => progress(Math.Min(0.98, at.TotalSeconds / seconds)), stop, folder);
            long size = new FileInfo(path).Length;
            if (options.MaxBytes is not { } limit || size <= limit)
                return;
            if (lossless)
                throw new ConversionException(new("{0} keeps everything, so it can't get smaller. Choose MP3 or Opus.", target.Name));
            shrink *= Math.Min(0.95, 0.98 * limit / size);
            if (attempt == 4)
                throw new ConversionException(SoundTooLong);
        }
    }

    /// <summary>All get the size of the largest one, with black beside what has another shape.</summary>
    private static void JoinVideos(List<Part> parts, Format target, Options options, string path, string folder, Action<double> progress, CancellationToken stop, (int Width, int Height, double Fps) whole)
    {
        var first = parts[0];
        double seconds = parts.Sum(part => part.Seconds);
        var (width, height, fps) = whole;
        bool hasSound = !options.RemoveSound && parts.Exists(part => part.Info.Sound is not null);
        var codec = CodecFor(target, options);
        string encoder = Software(codec);
        // As if it was one ordinary video. HDR becomes that too, because the parts can't differ.
        var video = first.Info.Video! with { Colors = "", Pixels = "yuv420p", Width = width, Height = height, Fps = fps, Rotation = 0, Codec = "" };
        int kbps = parts.Max(part => part.Info.Video!.Kbps);
        // What was small enough before is most likely small enough as it is, and doesn't have to fill up the limit.
        double? bits = options.MaxBytes is { } most && parts.Sum(part => part.Job.Source.Size) > most ? most * 8 * 0.97 / seconds : null;
        for (int attempt = 0; ; attempt++)
        {
            var fit = bits is { } room ? Fit.Choose(room, width, height, fps, hasSound) ?? throw new ConversionException(VideoTooLong) : null;
            string graph = Graph(fit?.Width ?? width, fit?.Height ?? height, fit?.Fps ?? fps);
            string[] how = fit is null ? Encoder(encoder, video, options, kbps) : [.. WithoutQuality(Encoder(encoder, video, options)), "-b:v", $"{fit.VideoBits}"];
            bool twice = fit is not null && encoder is "libx264" or "libvpx-vp9";
            if (twice)
                Run(graph, how, 1, 0, 0.5);
            Run(graph, how, twice ? 2 : 0, twice ? 0.5 : 0, 0.98, fit?.SoundBits);
            long size = new FileInfo(path).Length;
            if (options.MaxBytes is not { } limit || size <= limit)
                return;
            bits = bits is null ? limit * 8 * 0.97 / seconds : bits * Math.Min(0.95, 0.97 * limit / size);
            if (attempt == 5)
                throw new ConversionException(VideoTooLong);
        }

        string Graph(int wide, int high, double rate)
        {
            var graph = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                var (info, edit) = (parts[i].Info, parts[i].Edit);
                var own = edit.SizeOf(info.Video!.Shown);
                string filters = Filters(info.Video!, edit, VideoCodec.H264, Even(own.Width), Even(own.Height), false, null) is { } some ? some + "," : "";
                graph.Append(CultureInfo.InvariantCulture, $"[{i}:{info.Video!.Index}]{filters}scale='trunc(iw*sar/2)*2':ih,setsar=1,scale={wide}:{high}:force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,pad={wide}:{high}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={Ffmpeg.Number(rate)},format=yuv420p,setpts=PTS-STARTPTS[v{i}];");
                if (hasSound)
                    graph.Append(info.Sound is { } sound
                        ? $"[{i}:{sound.Index}]{Volume(options, 48000)}aresample=async=1:first_pts=0,{AlikeSound}[s{i}];"
                        : FormattableString.Invariant($"anullsrc=r=48000:cl=stereo,atrim=duration={info.Length.TotalSeconds:0.###},{AlikeSound}[s{i}];"));
            }

            for (int i = 0; i < parts.Count; i++)
                graph.Append(CultureInfo.InvariantCulture, $"[v{i}]").Append(hasSound ? $"[s{i}]" : "");
            return graph.Append(CultureInfo.InvariantCulture, $"concat=n={parts.Count}:v=1:a={(hasSound ? 1 : 0)}[v]{(hasSound ? "[a]" : "")}").ToString();
        }

        void Run(string graph, string[] how, int pass, double from, double to, int? soundBits = null)
        {
            List<string> arguments = [.. parts.SelectMany(part => Input(part.Job.Source, part.Edit)), "-filter_complex", graph, "-map", "[v]", .. how];
            if (pass > 0)
                arguments.AddRange(["-pass:v", $"{pass}", "-passlogfile:v", "pass"]);
            if (hasSound)
                arguments.AddRange(["-map", "[a]", "-c:a", target == Formats.WebM ? "libopus" : "aac", "-b:a", soundBits is { } few ? $"{few}" : $"{options.SoundBitrate ?? options.Pick(96, 160, 256)}k"]);
            if (pass == 1)
                arguments.AddRange(["-f", "null", "-"]);
            else
                AddEnd(arguments, parts[0].Info, target, options, path);
            Ffmpeg.Run(arguments, at => progress(from + (to - from) * Math.Clamp(at.TotalSeconds / seconds, 0, 1)), stop, folder);
        }
    }

    private static VideoCodec CodecFor(Format target, Options options)
    {
        var codec = options.Codec != VideoCodec.Auto ? options.Codec : target == Formats.WebM ? VideoCodec.Vp9 : VideoCodec.H264;
        if (!CanHold(target, codec))
            codec = target == Formats.WebM ? VideoCodec.Vp9 : VideoCodec.H264;
        return codec == VideoCodec.Vp9 && !Ffmpeg.Has("libvpx-vp9") ? VideoCodec.Av1 : codec;
    }
}
