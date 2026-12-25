namespace OddConverter.Engine;

/// <summary>How much of the quality to keep.</summary>
public enum Quality { Small, Good, Best }

/// <summary>What matters for a video.</summary>
public enum VideoGoal
{
    /// <summary>H.264 and AAC, which every phone, TV and program plays. Copied if it is that already.</summary>
    PlaysEverywhere,
    /// <summary>Copies picture and sound as they are if the new file can hold them. Takes seconds, and loses nothing.</summary>
    KeepAsIs,
}

public enum VideoCodec { Auto, H264, H265, Av1, Vp9 }

/// <summary>Whether the graphics card may do the work.</summary>
public enum GraphicsCard { Auto, Never, Always }

/// <summary>How files are converted. The defaults are right for most people.</summary>
public sealed record Options
{
    public Quality Quality { get; init; } = Quality.Good;

    /// <summary>1 to 100, instead of <see cref="Quality"/>.</summary>
    public int? ExactQuality { get; init; }

    /// <summary>A JPG that is only about to lose details keeps its picture exactly, instead of being made again.</summary>
    public bool KeepPicture { get; init; }

    /// <summary>The result never gets larger than this, or it fails and says so.</summary>
    public long? MaxBytes { get; init; }

    /// <summary>Pictures: the longest side in pixels. Videos: the height. Never makes anything larger, except drawings.</summary>
    public int? MaxPixels { get; init; }

    /// <summary>Pictures and videos: a share of their size instead of <see cref="MaxPixels"/>, such as 0.5 for half as wide and half as high.</summary>
    public double? Share { get; init; }

    /// <summary>How long that side may be.</summary>
    /// <param name="own">How long it is.</param>
    internal int? SideFor(double own) => Share is { } share ? Math.Max(1, (int)Math.Round(own * share)) : MaxPixels;

    internal bool KeepsSize => MaxPixels is null && Share is null;

    /// <summary>Where a photo or video was taken.</summary>
    public bool RemoveLocation { get; init; }

    /// <summary>Everything else that is written into the file: camera, date, author, titles.</summary>
    public bool RemoveDetails { get; init; }

    /// <summary>The result has the dates of the original.</summary>
    public bool KeepDates { get; init; } = true;

    public VideoGoal Goal { get; init; } = VideoGoal.PlaysEverywhere;
    public VideoCodec Codec { get; init; } = VideoCodec.Auto;
    public GraphicsCard GraphicsCard { get; init; } = GraphicsCard.Auto;
    public double? Fps { get; init; }
    public bool RemoveSound { get; init; }

    /// <summary>In kbit/s.</summary>
    public int? SoundBitrate { get; init; }

    /// <summary>All pictures become the pages of one PDF, instead of a PDF each.</summary>
    public bool OnePdf { get; init; } = true;

    /// <summary>All videos, sounds or PDFs become one, in their order.</summary>
    public bool Join { get; init; }

    /// <summary>What belongs together in one file. Files of two lists don't.</summary>
    public string Group { get; init; } = "";

    /// <summary>What someone changed about this one file: a part of it, turned, or without its edges.</summary>
    public Edit Edit { get; init; } = Edit.None;

    /// <summary>As loud as music and films on the internet are, so that nobody reaches for the volume.</summary>
    public bool EvenVolume { get; init; }

    /// <summary>By how many decibels it gets louder. What would be too loud then is held back.</summary>
    public int Louder { get; init; }

    internal bool ChangesVolume => EvenVolume || Louder > 0;

    /// <summary>The subtitles become part of the picture, for players that don't show them.</summary>
    public bool DrawSubtitles { get; init; }

    /// <summary>The pages of a PDF, such as "1-3, 7". Null is all of them.</summary>
    public string? Pages { get; init; }

    /// <summary>Files that have the wanted format already stay as they are, unless something else about them changes too.</summary>
    public bool LeaveSame { get; init; }

    internal bool OnlyChangesFormat => Quality != Quality.Small && ExactQuality is null && MaxBytes is null && KeepsSize && !RemoveLocation && !RemoveDetails && Codec == VideoCodec.Auto && Fps is null && !RemoveSound && SoundBitrate is null && !ChangesVolume && !DrawSubtitles && !Join && Pages is null && Edit == Edit.None;

    /// <summary>Where results go. Without one, beside the originals.</summary>
    public string? Folder { get; init; }

    /// <summary>What the result is called, with its extension. Without one, like the original.</summary>
    public string? FileName { get; init; }

    /// <summary>Files that have the name of a result are replaced. Without it, the result gets a number.</summary>
    public Replacing? Replace { get; init; }

    /// <summary>Files that have a result with this name already are left out, so that a folder can be done again.</summary>
    public bool SkipExisting { get; init; }

    /// <summary>The source is only a step on the way, such as a picture just taken from a video. So it is not there already.</summary>
    internal bool IsTaken { get; init; }

    /// <summary>How results are called, with <c>{name}</c>, <c>{number}</c> and <c>{date}</c> in it. Null is like the original.</summary>
    public string? NamePattern { get; init; }

    /// <summary>Which one of all files this is, for the names.</summary>
    public int Number { get; init; } = 1;

    /// <summary>How many files there are, so that all numbers get as many digits as the last one needs.</summary>
    public int Count { get; init; } = 1;

    /// <summary>The name it has gotten among files that would all be called the same, so that their numbers follow their order.</summary>
    internal string? Among { get; init; }

    internal string NameFor(Source source) => FileName is null && Among is not null ? Among : FileName is not null || NamePattern is not { Length: > 0 } pattern ? Path.GetFileNameWithoutExtension(FileName ?? source.Path) : Names.Fill(pattern, source, Number, Count);

    internal int Pick(int small, int good, int best) => Quality switch { Quality.Small => small, Quality.Best => best, _ => good };
}

/// <summary>Which files may be replaced: never an original, and never what was made in the same run.</summary>
public sealed class Replacing(IEnumerable<string> originals)
{
    private readonly HashSet<string> _taken = new(originals.Select(Path.GetFullPath), OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a result may have this name. From then on nothing else gets it.</summary>
    internal bool Claim(string path)
    {
        lock (_taken)
            return _taken.Add(Path.GetFullPath(path));
    }
}
