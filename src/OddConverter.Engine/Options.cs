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

    /// <summary>The result never gets larger than this, or it fails and says so.</summary>
    public long? MaxBytes { get; init; }

    /// <summary>Pictures: the longest side in pixels. Videos: the height. Never makes anything larger, except drawings.</summary>
    public int? MaxPixels { get; init; }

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

    /// <summary>Files that have the wanted format already stay as they are, unless something else about them changes too.</summary>
    public bool LeaveSame { get; init; }

    internal bool OnlyChangesFormat => Quality != Quality.Small && ExactQuality is null && MaxBytes is null && MaxPixels is null && !RemoveLocation && !RemoveDetails && Codec == VideoCodec.Auto && Fps is null && !RemoveSound && SoundBitrate is null;

    /// <summary>Where results go. Without one, beside the originals.</summary>
    public string? Folder { get; init; }

    /// <summary>What the result is called, with its extension. Without one, like the original.</summary>
    public string? FileName { get; init; }

    /// <summary>Files that have the name of a result are replaced. Without it, the result gets a number.</summary>
    public Replacing? Replace { get; init; }

    internal string NameFor(Source source) => Path.GetFileNameWithoutExtension(FileName ?? source.Path);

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
