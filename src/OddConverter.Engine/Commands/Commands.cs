using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Odd.Commands;
using OddConverter.Services;

namespace OddConverter.Engine;

/// <summary>
/// What only the app can do: the right-click menu, updates, its windows. On macOS and Linux that is this program, on
/// Windows the one beside it.
/// </summary>
internal delegate Task<(int Code, string Text)> AskApp(string[] question, CancellationToken stop);

/// <summary>
/// Everything the app can do, from a terminal or a script. How it reads and answers is the same in all Odd apps, and
/// comes from cli/Odd.Commands. docs/COMMANDS.md is made from this, and docs/FEATURES.md holds it against the window.
/// </summary>
internal static partial class Commands
{
    public static string Version => typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    /// <summary>For the program itself: with the real terminal, and Ctrl+C.</summary>
    public static int Run(string[] typed, AskApp app)
    {
        Unfinished.CleanUp(DataFolder.Find());
        return For(app).RunAsync(typed).GetAwaiter().GetResult();
    }

    public static CommandLine For(AskApp app)
    {
        var convert = new Command("convert FILE...", "Converts files, and folders with everything in them.", run => ConvertAsync(run, app))
        {
            Options =
            [
                new("--to FORMAT", "what it becomes, such as jpg, mp4, or mp3. Without it, the most likely one"),
                new("-o, --output PATH", "a folder, a file, or - for a pipe. Without it, beside the originals"),
                new("--fit SIZE", "not larger than this, such as 10MB"),
                new("--quality LEVEL", "small, good, best, or a number from 1 to 100"),
                new("--size PIXELS", "the longest side of pictures, or the height of videos, such as 1080"),
                new("--remove-location", "take out where a photo or video was taken"),
                new("--keep-location", "keep it, even if the settings say to remove it"),
                new("--remove-details", "take out camera, date, author, and location"),
                new("--separate-pdfs", "a PDF for each picture, instead of one for all"),
                new("--as-is", "copy video and sound without changing them, if the format can hold them"),
                new("--codec h264|h265|av1|vp9", "how a video is stored"),
                new("--fps NUMBER", "pictures per second, for videos"),
                new("--no-sound", "leave out the sound of a video"),
                new("--sound-bitrate NUMBER", "in kbit/s, such as 192"),
                new("--graphics auto|never|always", "whether the graphics card helps with videos"),
                new("--from FORMAT", "what comes through the pipe, when that can't be seen, such as csv"),
                Option.FilesFrom,
                new("--no-subfolders", "leave out what is in folders inside a folder"),
                new("--show", "show the new files in their folder when it is done"),
                Option.DryRun,
                new("--yes", "don't ask. Replaces files that have the name of a result, but never an original"),
                Option.Quiet,
                Option.Json,
            ],
            Examples =
            [
                "photo.heic --to jpg",
                "*.heic --to jpg",
                "holiday --to webp --size 1920 -o small",
                "clip.mov --fit 10MB",
                "*.jpg -o album.pdf",
                "- --to jpg < photo.heic > photo.jpg",
            ],
        };
        return new CommandLine("oddconverter", "converts pictures, videos, sound, tables, and more on your own computer.",
            convert,
            new Command("formats [FILE...]", "Shows all formats, or what these files can become.", ShowFormatsAsync)
            {
                Options = [Option.FilesFrom, Option.Json],
                Examples = ["formats photo.heic", "formats"],
            },
            new Command("settings [NAME] [VALUE]", "Shows all settings, shows one, or changes one.", run => SettingsAsync(run, app))
            {
                Options = [Option.Json],
                Examples = ["settings", "settings remove-location", "settings remove-location on", "settings language de"],
            },
            new Command("open [FILE...]", "Opens the window, with these files in it.", run => OpenAsync(run, app)) { Examples = ["open holiday", "open"] },
            new Command("update", "Gets the newest version.", run => TellAsync(run, app, "update", run.Has("--check") ? "check" : "install"))
            {
                Options = [new("--check", "only say if there is one")],
                Examples = ["update", "update --check"],
            },
            new Command("news [VERSION]", "Shows what is new in this version, or in another one.", run => TellAsync(run, app, "news", run.Words.FirstOrDefault() ?? Version)) { Examples = ["news"] },
            new Command("about", "Shows the version, where to get help, and where the settings are.", About) { Options = [Option.Json], Examples = ["about"] })
        {
            Usual = convert,
            Version = Version,
            Explain = problem => problem is NotDone ? problem.Message : problem is IOException or UnauthorizedAccessException ? Problems.Explain(problem).ToString() : null,
        };
    }

    /// <summary>It could not be done, and the message says why.</summary>
    private sealed class NotDone(string message) : Exception(message);

    /// <summary>Lets the app do it, and passes on what it says.</summary>
    private static async Task TellAsync(Run run, AskApp app, params string[] question)
    {
        var (code, text) = await app(question, run.Stop).ConfigureAwait(false);
        if (code != 0)
            throw new NotDone(text.Trim());
        if (text.Trim().Length > 0)
            run.Out.WriteLine(text.Trim());
    }

    private static readonly Json Plain = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    // The names in these are a promise to scripts. More can come, but none may go or change.
    // docs/COMMANDS.md describes them.

    /// <summary>One new file, or an original that did not become one.</summary>
    internal sealed record Result(string File, string State)
    {
        public string? From { get; init; }
        public string? To { get; init; }
        public string? Output { get; init; }
        public long? Bytes { get; init; }
        public string? Error { get; init; }
        public string? Message { get; init; }
        public bool? IsLoss { get; init; }
    }

    internal sealed record KnownFormat(string Id, string Name, string Kind, string[] Extensions, bool Reads, bool Makes);

    internal sealed record Possible(string File, string? Format, long? Bytes, bool? IsAnimated, string[]? Targets, string? Error, string? Message);

    internal sealed record NameAndValue(string Name, string Value);

    [JsonSerializable(typeof(Result))]
    [JsonSerializable(typeof(KnownFormat))]
    [JsonSerializable(typeof(Possible))]
    [JsonSerializable(typeof(NameAndValue))]
    private sealed partial class Json : JsonSerializerContext;
}
