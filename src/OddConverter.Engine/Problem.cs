using System.Globalization;

namespace OddConverter.Engine;

/// <summary>Something to tell the user. The text is in English; the app looks up its translation and then fills in the values.</summary>
public sealed record Message(string Text, params object[] Values)
{
    /// <summary>Something of the original is not in the result. Even who wants to hear nothing has to know that.</summary>
    public bool IsLoss { get; init; }

    public override string ToString() => Values.Length == 0 ? Text : string.Format(CultureInfo.CurrentCulture, Text, Values);

    public static implicit operator Message(string text) => new(text);
}

/// <summary>A file could not be converted, for a reason that people understand.</summary>
public sealed class ConversionException(Message reason, Exception? inner = null) : Exception(reason.ToString(), inner)
{
    public Message Reason { get; } = reason;
}

/// <summary>The file is fine as it is, so nothing was made of it.</summary>
public sealed class NothingToDoException(Message reason) : Exception(reason.ToString())
{
    public static readonly Message AsSmallAsItGets = "It is as small as it gets already.", FitsAlready = "It is small enough already.", OnlyLarger = "It would only get larger, not better.", IsThere = "There is a result with this name already.",
        OnlyWithLoss = "It can't get smaller without losing quality.";

    /// <summary>The new file is not smaller than the original, so there is no use for it.</summary>
    internal static NothingToDoException NotSmaller(Source source, Options options) => new(
        options.MaxBytes >= source.Size ? FitsAlready : options.MaxBytes is null && (options.ExactQuality >= 80 || options.ExactQuality is null && options.Quality == Quality.Best) ? OnlyLarger
        : source.Format.Id is "pdf" or "png" && options is { MaxBytes: null, ExactQuality: null } && options.Quality != Quality.Small ? OnlyWithLoss : AsSmallAsItGets);

    internal static Message Already(Format format) => new("It is {0} already.", format.Name);

    public Message Reason { get; } = reason;
}

public static class Problems
{
    public static readonly Message
        Damaged = "The file is damaged, or it is not what its name says.",
        Empty = "The file is empty.",
        Full = "There is not enough space on the disk.",
        InUse = "Another app is using the file.",
        Missing = "The file is not there anymore.",
        NoAccess = "You are not allowed to open this file.",
        NoSaving = "You can't save files in this folder. Choose another one.",
        TooSmall = "It can't get that small.",
        Stuck = "It stopped working on this file. Try again.",
        Unknown = "OddConverter can't read this kind of file.";

    /// <summary>Good to know about a result that is there.</summary>
    public static readonly Message
        PartsDamaged = new("Parts of this file are damaged, so something may be missing or look wrong.") { IsLoss = true },
        LettersGuessed = new("The file does not say how its letters are stored, so check that they are right.") { IsLoss = true };

    /// <summary>What went wrong, in plain words.</summary>
    public static Message Explain(Exception problem) => problem switch
    {
        ConversionException known => known.Reason,
        NothingToDoException fine => fine.Reason,
        AggregateException { InnerException: { } inner } => Explain(inner),
        FileNotFoundException or DirectoryNotFoundException => Missing,
        UnauthorizedAccessException => NoAccess,
        PathTooLongException => "The name of the file or its folder is too long.",
        IOException io when IsFull(io) => Full,
        IOException io when OperatingSystem.IsWindows() && (io.HResult & 0xFFFF) is 32 or 33 => InUse,
        OutOfMemoryException => "There is not enough memory for this file.",
        ImageMagick.MagickException when problem.Message.Contains("memory allocation failed", StringComparison.OrdinalIgnoreCase) => "There is not enough memory for this file.",
        ImageMagick.MagickResourceLimitErrorException => "The picture is too large for this computer.",
        ImageMagick.MagickException => Damaged,
        HttpRequestException => "The download did not work. Check your connection and try again.",
        InvalidDataException or FormatException => Damaged,
        _ => new("It did not work: {0}", problem.Message),
    };

    private static bool IsFull(IOException problem) => OperatingSystem.IsWindows() ? (problem.HResult & 0xFFFF) is 112 or 39 : problem.HResult == 28 || problem.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase);
}
