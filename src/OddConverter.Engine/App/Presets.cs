using OddConverter.Engine;

namespace OddConverter.Services;

/// <summary>One way to convert, in plain words.</summary>
/// <param name="Note">What it means, shown when the mouse is over it.</param>
/// <param name="AsksSize">Whether a size has to be typed.</param>
internal sealed record Preset(string Name, string Note, Func<Options, Options> Apply, bool AsksSize = false)
{
    public static readonly Preset
        Good = new("Good quality", "Looks the same, and is a lot smaller than it could be.", options => options),
        Small = new("Smaller file", "A bit less detail for a much smaller file.", options => options with { Quality = Quality.Small }),
        Smallest = new("Even smaller file", "For reading on a screen. Its pictures lose detail.", options => options with { Quality = Quality.Small, ExactQuality = 40 }),
        Best = new("Best quality", "For editing later. The files are larger.", options => options with { Quality = Quality.Best }),
        Fit = new("Fit into a file size", "Never larger than the size you type.", options => options, AsksSize: true),
        Everywhere = new("Plays everywhere", "Every phone, TV, and browser can play it.", options => options),
        Discord = new("Small enough for Discord", "Under 20 MB, so it can be sent without Nitro.", options => options with { MaxBytes = 20_000_000 }),
        AsIs = new("Keep as it is", "Only the file around it changes. Takes seconds and loses nothing, but not everything can play it.", options => options with { Goal = VideoGoal.KeepAsIs }),
        Same = new("Same quality", "Nothing gets lost.", options => options),
        Untouched = new(Same.Name, "The picture is not touched. Only what is written in the file changes.", options => options with { KeepPicture = true, Quality = Quality.Best });

    /// <summary>What makes a difference for this target, the best for most people first.</summary>
    /// <param name="isAgain">All of the files have that format already.</param>
    public static IReadOnlyList<Preset> For(Kind from, Format target, bool isAgain = false) => target.Id switch
    {
        "jpg" when from == Kind.Picture && isAgain => [Good, Small, Best, Fit, Untouched],
        "mp4" or "mov" => from == Kind.Video ? [Everywhere, Small, Discord, Fit, Best, AsIs] : [Good, Discord, Fit],
        "mkv" => from == Kind.Video ? [AsIs with { Name = "Good quality", Note = "What fits is copied, so nothing is lost." }, Small, Discord, Fit, Best] : [Good, Discord, Fit],
        "webm" => from == Kind.Video ? [Good, Small, Discord, Fit, Best] : [Good, Discord, Fit],
        "gif" => from == Kind.Video ? [Good, Small, Discord, Fit, Best] : [Good, Discord, Fit],
        "pdf" when from == Kind.Document => [Same, Small, Smallest, Fit],
        "pdf" when from != Kind.Picture => [],
        "jpg" when from == Kind.Video => [Good, Small, Best],
        "jpg" or "webp" or "avif" or "jxl" or "pdf" => [Good, Small, Best, Fit],
        "png" => from == Kind.Document ? [Good, Small, Best, Fit] : [Same, Fit],
        "mp3" or "m4a" or "ogg" or "opus" => [Good, Small, Best, Discord, Fit],
        _ => [],
    };
}
