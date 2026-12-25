using System.Globalization;
using System.Text.RegularExpressions;

namespace OddConverter.Engine;

internal sealed record VideoStream(int Index, string Codec, string Pixels, string Colors, int Width, int Height, double Fps, int Kbps, bool IsDefault)
{
    public int Rotation { get; init; }
    public int? DolbyProfile { get; init; }
    public bool IsInterlaced { get; init; }

    public bool IsHdr => Colors.Contains("smpte2084", StringComparison.Ordinal) || Colors.Contains("arib-std-b67", StringComparison.Ordinal);

    /// <summary>How wide a pixel is for its height. On DVDs and old camcorders they are not square.</summary>
    public double PixelShape { get; init; } = 1;

    /// <summary>8 bits and the colors in half the size, which is what every player can show.</summary>
    public bool IsOrdinary => Pixels is "yuv420p" or "yuvj420p" && !IsHdr;

    /// <summary>As it is seen: phones store upright videos lying on their side.</summary>
    public (int Width, int Height) Shown => Math.Abs(Rotation) % 180 == 90 ? (Height, Width) : (Width, Height);
}

internal sealed record SoundStream(int Index, string Codec, int Rate, string Channels, string Samples, int Kbps, bool IsDefault, string Language)
{
    public bool HasMoreThan16Bits => Samples.StartsWith("s32", StringComparison.Ordinal) || Samples.StartsWith("flt", StringComparison.Ordinal) && Codec.StartsWith("pcm", StringComparison.Ordinal) || Samples.Contains("24 bit", StringComparison.Ordinal);
}

internal sealed record TextStream(int Index, string Codec)
{
    public bool IsText => Codec is "subrip" or "srt" or "ass" or "ssa" or "webvtt" or "mov_text" or "text";
}

/// <summary>What is inside a video or sound file, read from what FFmpeg says about it.</summary>
internal sealed partial record MediaInfo(TimeSpan Length, IReadOnlyList<VideoStream> Videos, IReadOnlyList<SoundStream> Sounds, IReadOnlyList<TextStream> Texts, int? Cover, string CoverCodec, int Kbps)
{
    /// <summary>What is written about the whole file, such as its title.</summary>
    public IReadOnlyDictionary<string, string> Details { get; init; } = new Dictionary<string, string>();

    /// <summary>When it was recorded, in the words of the file. A camera without a clock writes 1904 or 1970.</summary>
    public string? Taken => Details.GetValueOrDefault("creation_time")?.Split(';')[0] is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) && date.Year > 1980 ? text : null;

    /// <summary>The same as a date, where it was recorded if the file says so.</summary>
    public DateTime? TakenOn =>
        DateTimeOffset.TryParse(Details.GetValueOrDefault("com.apple.quicktime.creationdate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var there) ? there.DateTime
        : Taken is { } text ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).LocalDateTime : null;

    public VideoStream? Video => Videos.OrderByDescending(video => video.IsDefault).FirstOrDefault();
    public SoundStream? Sound => Sounds.OrderByDescending(sound => sound.IsDefault).FirstOrDefault();

    public static MediaInfo Read(string path, CancellationToken stop)
    {
        string text = Ffmpeg.Describe(path, stop);
        return Parse(text) ?? throw new FfmpegException(text.Split('\n').LastOrDefault(line => line.Contains("Error", StringComparison.Ordinal) || line.Contains("Invalid", StringComparison.Ordinal)) ?? "Invalid data found");
    }

    internal static MediaInfo? Parse(string text)
    {
        if (!text.Contains("Input #0", StringComparison.Ordinal))
            return null;
        text = text.ReplaceLineEndings("\n");
        var time = Duration().Match(text);
        var length = time.Success
            ? new TimeSpan(0, int.Parse(time.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(time.Groups[2].Value, CultureInfo.InvariantCulture), 0) + TimeSpan.FromSeconds(double.Parse(time.Groups[3].Value, CultureInfo.InvariantCulture))
            : TimeSpan.Zero;
        var whole = Bitrate().Match(text);
        var videos = new List<VideoStream>();
        var sounds = new List<SoundStream>();
        var texts = new List<TextStream>();
        int? cover = null;
        string coverCodec = "";
        foreach (var part in StreamStart().Split(text).Skip(1))
        {
            string line = part.Split('\n')[0];
            if (Stream().Match(line) is not { Success: true } match)
                continue;
            int index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            string kind = match.Groups[3].Value, rest = match.Groups[4].Value, codec = rest.Split([' ', ','], 2)[0];
            bool isDefault = line.Contains("(default)", StringComparison.Ordinal);
            int kbps = Rate(line);
            if (kind == "Video" && line.Contains("(attached pic)", StringComparison.Ordinal))
            {
                (cover, coverCodec) = (cover ?? index, cover is null ? codec : coverCodec);
            }
            else if (kind == "Video" && Size().Match(rest) is { Success: true } size)
            {
                var pixels = Pixels().Match(rest);
                var fps = Fps().Match(rest);
                var turned = Turned().Match(part);
                var dolby = Dolby().Match(part);
                var shape = Shape().Match(rest);
                videos.Add(new VideoStream(index, codec, pixels.Groups[1].Value, pixels.Groups[2].Value,
                    int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(size.Groups[2].Value, CultureInfo.InvariantCulture),
                    fps.Success ? double.Parse(fps.Groups[1].Value, CultureInfo.InvariantCulture) * (fps.Groups[2].Value == "k" ? 1000 : 1) : 0, kbps, isDefault)
                {
                    Rotation = turned.Success ? (int)Math.Round(double.Parse(turned.Groups[1].Value, CultureInfo.InvariantCulture)) : 0,
                    DolbyProfile = dolby.Success ? int.Parse(dolby.Groups[1].Value, CultureInfo.InvariantCulture) : null,
                    IsInterlaced = Interlaced().IsMatch(rest),
                    PixelShape = shape.Success && double.Parse(shape.Groups[1].Value, CultureInfo.InvariantCulture) / double.Parse(shape.Groups[2].Value, CultureInfo.InvariantCulture) is > 0.1 and < 10 and var wide ? wide : 1,
                });
            }
            else if (kind == "Audio" && codec != "none")
            {
                var details = Sound_().Match(rest);
                sounds.Add(new SoundStream(index, codec, details.Success ? int.Parse(details.Groups[1].Value, CultureInfo.InvariantCulture) : 0, details.Groups[2].Value.Trim(), details.Groups[3].Value.Trim(), kbps, isDefault, match.Groups[2].Value));
            }
            else if (kind == "Subtitle")
            {
                texts.Add(new TextStream(index, codec));
            }
        }

        var about = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match detail in Detail().Matches(text[..(time.Success ? time.Index : 0)]))
            about.TryAdd(detail.Groups[1].Value, detail.Groups[2].Value.Trim());
        return new MediaInfo(length, videos, sounds, texts, cover, coverCodec, whole.Success ? int.Parse(whole.Groups[1].Value, CultureInfo.InvariantCulture) : 0) { Details = about };
    }

    private static int Rate(string line) => Kilobits().Match(line) is { Success: true } rate ? int.Parse(rate.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"^    (\S[^:\n]*?)\s*: (.+)$", RegexOptions.Multiline)] private static partial Regex Detail();
    [GeneratedRegex(@"Duration: (\d+):(\d+):([\d.]+)")] private static partial Regex Duration();
    [GeneratedRegex(@"Duration:.*bitrate: (\d+) kb/s")] private static partial Regex Bitrate();
    [GeneratedRegex(@"^\s*Stream (?=#0:\d)", RegexOptions.Multiline)] private static partial Regex StreamStart();
    [GeneratedRegex(@"^#0:(\d+)(?:\[[^\]]*\])?(?:\((\w+)\))?: (Video|Audio|Subtitle): (.*)$")] private static partial Regex Stream();
    [GeneratedRegex(@", (\d{1,5})x(\d{1,5})\b")] private static partial Regex Size();
    [GeneratedRegex(@", ((?:yuv|yuvj|yuva|gbr|gbra|rgb|bgr|rgba|bgra|argb|abgr|gray|pal|nv|p0|p2|p4|mono|ya|x2|0rgb|0bgr|uyvy|yuyv|yvyu|bayer|xyz)\w*)(?:\(([^)]*)\))?")] private static partial Regex Pixels();
    [GeneratedRegex(@", ([\d.]+)(k?) fps")] private static partial Regex Fps();
    [GeneratedRegex(@"\bSAR (\d+):(\d+)")] private static partial Regex Shape();
    [GeneratedRegex(@"rotation of (-?[\d.]+) degrees")] private static partial Regex Turned();
    [GeneratedRegex(@"DOVI configuration record:.*?profile: (\d+)")] private static partial Regex Dolby();
    [GeneratedRegex(@"\b(top|bottom) (first|coded first)")] private static partial Regex Interlaced();
    [GeneratedRegex(@", (\d+) Hz, ([^,]+), ([^,]+)")] private static partial Regex Sound_();
    [GeneratedRegex(@", (\d+) kb/s")] private static partial Regex Kilobits();
}
