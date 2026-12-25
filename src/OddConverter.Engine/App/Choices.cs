using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using OddConverter.Engine;

namespace OddConverter.Services;

/// <summary>
/// What someone chose for files of one kind, as the window shows it. Null is what OddConverter thinks is best. With a name
/// it is a preset of theirs, which the settings keep and the command line knows too.
/// </summary>
internal sealed partial record Choices
{
    /// <summary>What it is called, if it is kept.</summary>
    public string? Name { get; init; }

    /// <summary>What files it is for: the key of a list in the window, such as "picture".</summary>
    public string For { get; init; } = "";

    /// <summary>The format, by its id.</summary>
    public string To { get; init; } = "";

    /// <summary>Which of <see cref="Preset.For"/> it began with.</summary>
    public string? Way { get; init; }

    /// <summary>As typed, for the ways that ask for one.</summary>
    public string Size { get; init; } = "10 MB";

    /// <summary>In pixels, or as a share such as "50%".</summary>
    public string? Side { get; init; }

    public int? Quality { get; init; }
    public int? Bitrate { get; init; }
    public double? Fps { get; init; }
    public VideoCodec Codec { get; init; }
    public bool NoSound { get; init; }
    public bool EvenVolume { get; init; }
    public int Louder { get; init; }
    public bool DrawSubtitles { get; init; }
    public bool RemoveDetails { get; init; }
    public bool? RemoveLocation { get; init; }

    /// <summary>All of them become one file.</summary>
    public bool? Together { get; init; }

    [JsonIgnore] public Format? Target => Formats.Find(To);

    /// <summary>Whether what was typed makes sense.</summary>
    [JsonIgnore] public bool IsRight => (Way != Preset.Fit.Name || ByteSize.Parse(Size) is not null) && (Side is null || TryReadSide(Side, out _, out _));

    /// <summary>Reads "1920", "1,920", "50%" and, as in Turkish, "%50".</summary>
    public static bool TryReadSide(string text, out int? pixels, out double? share)
    {
        (pixels, share) = (null, null);
        text = Thousands().Replace(text.Trim(), "");
        bool isShare = text.StartsWith('%') || text.EndsWith('%');
        if (!int.TryParse(text.Trim('%', ' ', '\u00A0', '\u202F'), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            return false;
        if (isShare)
            share = number / 100.0;
        else
            pixels = number;
        return isShare ? number is >= 1 and <= 100 : number is >= 16 and <= 30_000;
    }

    /// <summary>What stands between thousands: 30,000 or 30.000 or 30 000.</summary>
    [GeneratedRegex(@"(?<=\d)[.,'’ \u00A0\u202F](?=\d{3}(\D|$))")] private static partial Regex Thousands();

    /// <summary>For the engine.</summary>
    /// <param name="isAgain">All of the files have that format already, and only become smaller.</param>
    public Options ToOptions(Preferences preferences, Kind from, bool isAgain)
    {
        var target = Target ?? throw new InvalidOperationException(To);
        _ = TryReadSide(Side ?? "", out var pixels, out var share);
        var options = new Options
        {
            Folder = preferences.Folder,
            NamePattern = preferences.NamePattern,
            SkipExisting = preferences.SkipExisting,
            GraphicsCard = preferences.UseGraphicsCard ? GraphicsCard.Auto : GraphicsCard.Never,
            RemoveLocation = RemoveLocation ?? preferences.RemoveLocation,
            RemoveDetails = RemoveDetails,
            MaxPixels = pixels,
            Share = share,
            Fps = Fps,
            OnePdf = Together ?? true,
            Join = (Together ?? false) && CanJoin(from, target),
            LeaveSame = !isAgain,
        };
        if (target.Kind is Kind.Video or Kind.Sound && from is Kind.Video or Kind.Sound)
            options = options with { EvenVolume = EvenVolume, Louder = Louder };
        if (target.Kind == Kind.Video)
            options = options with { Codec = Media.CanHold(target, Codec) && (Codec != VideoCodec.Vp9 || target == Formats.WebM) ? Codec : VideoCodec.Auto, RemoveSound = NoSound, DrawSubtitles = DrawSubtitles && from == Kind.Video };
        if (target.Kind == Kind.Sound)
            options = options with { SoundBitrate = Bitrate };
        if (target.Kind == Kind.Picture)
            options = options with { ExactQuality = Quality };
        var ways = Preset.For(from, target, isAgain);
        var way = ways.FirstOrDefault(way => way.Name == Way) ?? ways.FirstOrDefault();
        options = way?.Apply(options) ?? options;
        if (way is { AsksSize: true })
            options = options with { MaxBytes = ByteSize.Parse(Size) };
        // MKV holds nearly everything, so it is only copied while nothing else is wanted.
        if (options.Goal == VideoGoal.KeepAsIs && way!.Name != Preset.AsIs.Name && (!options.KeepsSize || options.Fps is not null || options.Codec != VideoCodec.Auto || options.DrawSubtitles))
            return options with { Goal = VideoGoal.PlaysEverywhere };
        // Keeping it as it is and making it smaller can't both be.
        return options.Goal == VideoGoal.KeepAsIs ? options with { MaxPixels = null, Share = null, Fps = null, Codec = VideoCodec.Auto, DrawSubtitles = false } : options;
    }

    /// <summary>Whether many of them can become one file. Pictures do so as a PDF, unless someone wants one each.</summary>
    public static bool CanJoin(Kind from, Format target) => from is Kind.Video or Kind.Sound && target.Kind is Kind.Video or Kind.Sound || from == Kind.Document && target == Formats.Pdf;
}
