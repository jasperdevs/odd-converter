using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Odd.Commands;
using OddConverter.Engine;
using OddConverter.Services;
using Xunit;

namespace OddConverter.Tests;

[Collection("Settings")]
public sealed partial class CommandLineTests : IDisposable
{
    private static readonly CommandLine _program = Commands.For((_, _) => Task.FromResult((0, "")));
    private readonly Samples _samples;
    private readonly string _folder;

    public CommandLineTests(Samples samples)
    {
        (_samples, _folder) = (samples, samples.Empty());
        AppPaths.Override = samples.Empty();
        Preferences.Change(now => (now.RemoveLocation, now.UseGraphicsCard, now.Folder, now.Language, now.UiScale) = (false, true, null, "auto", 1));
    }

    public void Dispose() => AppPaths.Override = null;

    private string In(string name) => Path.Combine(_folder, name);

    internal static Task<(int Code, string Out, string Errors)> Run(params string[] typed) => RunAsync(typed);

    /// <param name="answers">What someone types when asked. Without it, it is a script.</param>
    private static async Task<(int Code, string Out, string Errors)> RunAsync(string[] typed, string? answers = null, byte[]? sent = null, Stream? received = null, AskApp? app = null, CancellationToken stop = default)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        using var terminal = new Terminal(output, errors, answers, sent is null ? null : new MemoryStream(sent), received);
        int code = await Commands.For(app ?? ((_, _) => Task.FromResult((1, "This needs the app, and it is not here.")))).RunAsync(typed, terminal, stop);
        return (code, output.ToString().Trim(), errors.ToString().Trim());
    }

    private static List<JsonElement> Lines(string json) => [.. json.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonDocument.Parse(line).RootElement)];

    [Fact]
    public async Task Converts_and_says_what_it_made()
    {
        var good = await Run(_samples["photo.jpg"], _samples["clear.png"], "--to", "webp", "-o", _folder, "--size=50", "--quiet");
        Assert.Equal((0, ""), (good.Code, good.Errors));
        Assert.Equal([In("clear.webp"), In("photo.webp")], good.Out.Split(Environment.NewLine).Order());
        Assert.True(File.Exists(In("photo.webp")));
        // The same with the word for it. Sizes are a note, because programs want the names and nothing else.
        var bmp = await Run("convert", _samples["photo.jpg"], "--to", "bmp", "-o", _folder);
        Assert.Equal((0, In("photo.bmp")), (bmp.Code, bmp.Out));
        Assert.Matches(@"1 new file, \S+ \w+ → \S+ \w+\.$", bmp.Errors);
        File.WriteAllLines(In("names.txt"), [_samples["photo.jpg"], _samples["clear.png"]]);
        Assert.Equal(2, (await Run("--files-from", In("names.txt"), "--to", "tiff", "-o", _folder)).Out.Split(Environment.NewLine).Length);
    }

    [Fact]
    public async Task Ends_with_what_happened()
    {
        Assert.Equal(1, (await Run(_samples["photo.jpg"], _samples["nothing.jpg"], "--to", "png", "-o", _folder)).Code);
        Assert.Equal(1, (await Run("", _samples["clear.png"], "--to", "jpg", "-o", _folder)).Code);
        Assert.True(File.Exists(In("clear.jpg")));
        foreach (var wrong in (string[][])[["--to", "jpg"], [_samples["photo.jpg"], "--to", "pptx"], [_samples["photo.jpg"], "--oops"], [_samples["photo.jpg"], "-to", "webp"], [_samples["photo.jpg"], "--quality"], [_samples["photo.jpg"], "--output="],
                     [_samples["photo.jpg"], "--quality", "101"], [_samples["photo.jpg"], "--fit", "much"], [_samples["photo.jpg"], "--codec", "x"], [_samples["photo.jpg"], "--json=yes"], [_samples["photo.jpg"], "--as-is", "--size", "100"], [_samples["photo.jpg"], "-", "--to", "png"]])
        {
            var (code, text, errors) = await Run(wrong);
            Assert.Equal((2, ""), (code, text));
            Assert.StartsWith("oddconverter: ", errors, StringComparison.Ordinal);
        }

        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        Assert.Equal(130, (await RunAsync([_samples["photo.jpg"], "--to", "webp", "-o", _folder], stop: stopped.Token)).Code);
        Assert.False(File.Exists(In("photo.webp")));
    }

    [Fact]
    public async Task Output_can_be_a_file_and_is_only_replaced_on_demand()
    {
        string own = In("Mine.jpeg"), original = File.ReadAllText(_samples["clear.png"], Encoding.Latin1);
        Assert.Equal((0, own), await Run(_samples["clear.png"], "-o", own) is var made ? (made.Code, made.Out) : default);
        Assert.Contains("white", made.Errors, StringComparison.Ordinal); // a JPG can't be see-through
        File.WriteAllText(own, "older");
        var refused = await Run(_samples["clear.png"], "-o", own);
        Assert.Equal((3, "older"), (refused.Code, File.ReadAllText(own)));
        Assert.Contains("--yes", refused.Errors, StringComparison.Ordinal);
        Assert.Equal((3, "older"), ((await RunAsync([_samples["clear.png"], "-o", own], answers: "\n")).Code, File.ReadAllText(own)));
        Assert.Equal(0, (await Run(_samples["clear.png"], "-o", own, "--dry-run")).Code); // it only says what it would do
        Assert.Equal(own, (await Run(_samples["clear.png"], "-o", own, "--yes")).Out);
        File.WriteAllText(own, "older");
        Assert.Equal(0, (await RunAsync([_samples["clear.png"], "-o", own], answers: "y\n")).Code);
        Assert.StartsWith("ÿØÿ", File.ReadAllText(own, Encoding.Latin1), StringComparison.Ordinal);
        Assert.Equal(2, (await Run(_samples["clear.png"], "-o", In("a.jpg"), "--to", "png")).Code);
        Assert.Equal(2, (await Run(_samples["clear.png"], "-o", In("a.pptx"))).Code);
        Assert.Equal(2, (await Run(_samples["clear.png"], _samples["photo.jpg"], "-o", In("a.webp"))).Code);
        Assert.Equal(0, (await Run(_samples["clear.png"], _samples["photo.jpg"], "-o", In("both.pdf"))).Code);
        Assert.Equal(0, (await Run(_samples["clear.png"], "--to", "jpg", "-o", In("v1.png") + "/")).Code);
        Assert.True(File.Exists(Path.Combine(In("v1.png"), "clear.jpg")));

        // An original is never replaced, and two results never replace each other.
        File.Copy(_samples["photo.jpg"], In("one.jpg"));
        File.Copy(_samples["clear.png"], In("one.png"));
        byte[] before = File.ReadAllBytes(In("one.jpg"));
        Assert.Equal(2, (await Run(In("one.jpg"), "--quality", "10", "-o", In("one.jpg"), "--yes")).Code);
        Assert.Equal(0, (await Run(In("one.jpg"), "--quality", "10", "--to", "jpg", "--yes")).Code);
        Assert.Equal(before, File.ReadAllBytes(In("one.jpg")));
        Assert.True(File.Exists(In("one (2).jpg")));
        var two = await Run(In("one.jpg"), In("one.png"), "--to", "webp", "--yes");
        Assert.Equal(2, two.Out.Split(Environment.NewLine).Distinct().Count());
        Assert.Equal(two.Out.Split(Environment.NewLine).Order(), (await Run(In("one.jpg"), In("one.png"), "--to", "webp", "--yes")).Out.Split(Environment.NewLine).Order());
        Assert.Equal(original, File.ReadAllText(_samples["clear.png"], Encoding.Latin1));
    }

    [Fact]
    public async Task Reads_from_a_pipe_and_writes_to_one()
    {
        async Task<(int Code, byte[] Bytes, string Errors)> Pipe(byte[] sent, params string[] typed)
        {
            var received = new MemoryStream();
            var (code, text, errors) = await RunAsync(typed, sent: sent, received: received);
            Assert.Equal("", text);
            return (code, received.ToArray(), errors);
        }

        byte[] picture = File.ReadAllBytes(_samples["clear.png"]);
        var jpg = await Pipe(picture, "-", "--to", "jpg");
        Assert.Equal(0, jpg.Code);
        Assert.Equal([0xFF, 0xD8, 0xFF], jpg.Bytes[..3]);
        var table = await Pipe("a,b\n1,2\n"u8.ToArray(), "-", "--from", "csv", "--to", "json");
        Assert.Equal("""[{"a":1,"b":2}]""", Regex.Replace(Encoding.UTF8.GetString(table.Bytes), @"\s", ""));
        Assert.Equal(1, (await Pipe("a,b\n1,2\n"u8.ToArray(), "-", "--to", "json")).Code);
        Assert.Equal(1, (await Pipe([], "-", "--to", "json")).Code);
        Assert.Equal([0xFF, 0xD8, 0xFF], (await Pipe([], _samples["clear.png"], "--to", "jpg", "-o", "-")).Bytes[..3]);
        // Small enough already: then it is the file as it was, and not nothing.
        Assert.Equal(picture, (await Pipe(picture, "-", "--to", "png", "--fit", "10MB")).Bytes);
        Assert.Equal(In("piped.webp"), (await RunAsync(["-", "-o", In("piped.webp")], sent: picture)).Out);
        // Right in a terminal: text can be read there, a picture can't.
        File.WriteAllText(In("t.csv"), "a,b\n1,2\n");
        Assert.Contains("\"b\": 2", (await RunAsync([In("t.csv"), "--to", "json", "-o", "-"], answers: "")).Out, StringComparison.Ordinal);
        Assert.Equal((2, ""), await RunAsync([_samples["clear.png"], "--to", "jpg", "-o", "-"], answers: "") is var seen ? (seen.Code, seen.Out) : default);
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetTempPath(), $"oddconverter-{Environment.ProcessId}-*"), folder => File.Exists(Path.Combine(folder, "pipe")));
    }

    [Fact]
    public async Task Knows_wildcards_and_folders()
    {
        Directory.CreateDirectory(In("deep/er"));
        foreach (var place in (string[])["a.png", "b.png", "c.txt", "deep/d.png", "deep/er/e.png"])
            File.Copy(_samples["clear.png"], In(place));
        async Task<string> Made(params string[] arguments) => string.Join(' ', Lines((await Run([.. arguments, "--to", "jpg", "--dry-run", "--json"])).Out).Select(line => Path.GetFileNameWithoutExtension(line.GetProperty("file").GetString())));
        Assert.Equal("a b", await Made(In("*.png")));
        Assert.Equal("a", await Made(In("?.png"), In("b.png")) is var both && both == "a b" ? "a" : both);
        Assert.Equal("d", await Made(In("*/*.png")));
        Assert.Equal("a b d e", string.Join(' ', (await Made(_folder)).Split(' ').Order()));
        Assert.Equal("a b", await Made(_folder, "--no-subfolders"));
        Assert.Equal(1, (await Run(In("*.gif"), "--to", "jpg")).Code);
        Assert.Empty(Directory.GetFiles(_folder, "*.jpg", SearchOption.AllDirectories)); // a dry run makes nothing
        // What is a JPG already is left alone in a mix.
        File.Copy(_samples["photo.jpg"], In("p.jpg"));
        Assert.Equal(0, (await Run(In("*.png"), In("p.jpg"), "--to", "jpg")).Code);
        Assert.False(File.Exists(In("p (2).jpg")));
    }

    [Fact]
    public async Task Answers_in_json()
    {
        File.WriteAllText(In("empty.png"), "");
        File.WriteAllText(In("lost.json"), """{"a":null,"b":1}""");
        var (code, text, errors) = await Run(_samples["clear.png"], In("empty.png"), "--to", "jpg", "-o", _folder, "--json");
        var lines = Lines(text);
        Assert.Equal((1, 2), (code, lines.Count));
        string? Of(int line, string name) => lines[line].TryGetProperty(name, out var value) ? value.ToString() : null;
        int good = Of(0, "state") == "converted" ? 0 : 1;
        Assert.Equal((_samples["clear.png"], "converted", "png", "jpg", In("clear.jpg"), $"{new FileInfo(In("clear.jpg")).Length}", null), (Of(good, "file"), Of(good, "state"), Of(good, "from"), Of(good, "to"), Of(good, "output"), Of(good, "bytes"), Of(good, "error")));
        Assert.Equal((In("empty.png"), "failed", "empty", null), (Of(1 - good, "file"), Of(1 - good, "state"), Of(1 - good, "error"), Of(1 - good, "output")));
        Assert.Contains("empty.png", errors, StringComparison.Ordinal);
        Assert.Contains("left out", (await Run(In("lost.json"), "--to", "toml")).Errors, StringComparison.Ordinal);
        Assert.True(Lines((await Run(In("lost.json"), "--to", "toml", "--json")).Out)[0].GetProperty("isLoss").GetBoolean());
        foreach (var command in (string[][])[["formats"], ["formats", _samples["photo.jpg"]], ["settings"], ["settings", "language"], ["about"]])
            Assert.NotEmpty(Lines((await Run([.. command, "--json"])).Out));
        // Every field is a promise, and the page has all of them.
        string page = File.ReadAllText(Path.Combine(Root(), "docs/COMMANDS.md"));
        foreach (var kind in new[] { typeof(Commands.Result), typeof(Commands.KnownFormat), typeof(Commands.Possible), typeof(Commands.NameAndValue) })
            Assert.All(kind.GetProperties(BindingFlags.Instance | BindingFlags.Public), field => Assert.Contains($"`{JsonNamingPolicy.CamelCase.ConvertName(field.Name)}`", page, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Settings_are_those_of_the_app()
    {
        foreach (var (name, value, shown) in ((string, string, string)[])[("remove-location", "on", "on"), ("graphics-card", "off", "off"), ("open-folder", "yes", "on"), ("message", "off", "off"), ("check-updates", "off", "off"), ("show-news", "off", "off"), ("ui-scale", "120%", "120"), ("language", "EN", "en"), ("folder", _folder, _folder), ("folder", "original", "original")])
        {
            Assert.Equal((0, "", ""), await Run("settings", name, value));
            Assert.Equal((0, shown, ""), await Run("settings", name));
        }

        Assert.Contains("\"UiScale\": 1.2", File.ReadAllText(AppPaths.SettingsFile), StringComparison.Ordinal);
        Assert.True(Preferences.Current.RemoveLocation);
        foreach (var (name, value) in ((string, string)[])[("remove-location", "maybe"), ("ui-scale", "500"), ("language", "klingon"), ("folder", In("nowhere")), ("file-menu", "perhaps"), ("nothing", "on")])
            Assert.Equal(2, (await Run("settings", name, value)).Code);
        var asked = new List<string>();
        foreach (var typed in (string[])["settings file-menu on", "settings terminal off", "update --check", "update", "news 1.0.0"])
            Assert.Equal((0, "on", ""), await RunAsync(typed.Split(' '), app: App));
        await RunAsync(["open", _folder], app: App);
        Assert.Equal((0, "on", ""), await RunAsync(["settings", "file-menu"], app: App));
        Task<(int, string)> App(string[] question, CancellationToken stop) { asked.Add(string.Join(' ', question)); return Task.FromResult((0, "on")); }
        Assert.Equal(["file-menu on", "terminal off", "update check", "update install", "news 1.0.0", "open " + _folder, "file-menu status"], asked);
        Assert.Equal(1, (await Run("update")).Code); // without the app
    }

    [Fact]
    public async Task A_change_from_elsewhere_is_not_lost()
    {
        Preferences.Load();
        File.WriteAllText(AppPaths.SettingsFile, """{ "RemoveLocation": true }""");
        File.SetLastWriteTimeUtc(AppPaths.SettingsFile, DateTime.UtcNow.AddMinutes(1));
        Preferences.Change(now => now.UseGraphicsCard = false);
        Assert.Contains("\"RemoveLocation\": true", File.ReadAllText(AppPaths.SettingsFile), StringComparison.Ordinal);
        await Task.CompletedTask;
    }

    /// <summary>After a change of the commands, run this once with UPDATE_COMMANDS=1.</summary>
    [Fact]
    public async Task The_page_of_commands_is_up_to_date()
    {
        string file = Path.Combine(Root(), "docs/COMMANDS.md"), page = Help.Markdown(_program, "All commands").ReplaceLineEndings("\n");
        string there = File.ReadAllText(file).ReplaceLineEndings("\n"), rest = there[there.IndexOf("## Good to know", StringComparison.Ordinal)..];
        if (Environment.GetEnvironmentVariable("UPDATE_COMMANDS") is not null)
            File.WriteAllText(file, page + "\n" + rest);
        Assert.Equal(page + "\n" + rest, File.ReadAllText(file).ReplaceLineEndings("\n"));

        Assert.Equal("oddconverter " + Commands.Version, (await Run("--version")).Out);
        Assert.Contains("HEIC", (await Run("formats")).Out, StringComparison.Ordinal);
        Assert.Contains("png", (await Run("formats", _samples["photo.jpg"])).Out, StringComparison.Ordinal);
        foreach (var command in _program.Commands)
        {
            Assert.All((await Run(command.Name, "--help")).Out.Split(Environment.NewLine), line => Assert.True(line.Length <= 80 || line.Contains("completions", StringComparison.Ordinal), line));
            Assert.All(command.Examples, example => Assert.All(Regex.Matches(example, @"(?<=\s)--?[a-z][a-z-]*").Select(match => match.Value), option => Assert.Contains(command.Options, one => one.Name == option || one.Short == option)));
        }
    }

    [Fact]
    public void The_window_writes_commands_that_mean_the_same()
    {
        var source = Source.Open(_samples["photo.jpg"]);
        var options = new Options { MaxBytes = 10_000_000, Quality = Quality.Small, MaxPixels = 1080, RemoveLocation = true, RemoveDetails = true, OnePdf = false, Codec = VideoCodec.H265, Fps = 30, RemoveSound = true, SoundBitrate = 128, Folder = _folder };
        string command = Commands.Write([source], Formats.Pdf, options, new Preferences());
        foreach (var part in (string[])["--to pdf", "--fit 10000000B", "--quality small", "--size 1080", "--remove-location", "--remove-details", "--separate-pdfs", "--codec h265", "--fps 30", "--no-sound", "--sound-bitrate 128", "--output"])
            Assert.Contains(part, command, StringComparison.Ordinal);
        Assert.EndsWith("--to jpg", Commands.Write([source], Formats.Jpg, new Options(), new Preferences()), StringComparison.Ordinal);
        Assert.EndsWith("--keep-location", Commands.Write([source], Formats.Jpg, new Options(), new Preferences { RemoveLocation = true }), StringComparison.Ordinal);
        Assert.Contains("--as-is", Commands.Write([source], Formats.Mkv, new Options { Goal = VideoGoal.KeepAsIs }, new Preferences()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Changes_one_file_as_the_window_can()
    {
        Assert.Equal(0, (await Run(_samples["photo.jpg"], "--to", "png", "-o", In("turned.png"), "--turn", "right", "--crop", "1:1", "--size", "50%")).Code);
        using (var picture = new ImageMagick.MagickImage(In("turned.png")))
            Assert.Equal((60u, 60u), (picture.Width, picture.Height));
        Assert.Equal(0, (await Run(_samples["pages.pdf"], _samples["photo.jpg"], "-o", In("all.pdf"), "--join")).Code);
        Assert.Equal(4, PdfReader.Count(Source.Open(In("all.pdf"))));
        Assert.Equal(0, (await Run(_samples["pages.pdf"], "-o", In("two.pdf"), "--pages", "2-")).Code);
        Assert.Equal(2, PdfReader.Count(Source.Open(In("two.pdf"))));
        foreach (var wrong in (string[][])[["--turn", "up"], ["--crop", "wide"], ["--start", "1:99"], ["--start", "5", "--end", "3"], ["--pages", "x"], ["--name", "{oops}"], ["--name", "a/b"], ["--size", "150%"], ["--preset", "nothing"], ["--join", "--separate-pdfs"]])
            Assert.Equal((2, ""), await CodeAndText([_samples["photo.jpg"], "--to", "jpg", .. wrong]));
        async Task<(int, string)> CodeAndText(string[] typed) { var (code, text, _) = await Run(typed); return (code, text); }
    }

    [Fact]
    public async Task Names_follow_a_pattern_and_what_is_there_can_be_left_out()
    {
        string[] typed = [_samples["photo.jpg"], _samples["clear.png"], "--to", "webp", "-o", _folder, "--name", "{name}-{number}"];
        Assert.Equal([In("clear-2.webp"), In("photo-1.webp")], (await Run(typed)).Out.Split(Environment.NewLine).Order());
        var again = await Run([.. typed, "--skip-existing", "--json"]);
        Assert.All(Lines(again.Out), line => Assert.Equal("unchanged", line.GetProperty("state").GetString()));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
        Assert.Equal((0, "", ""), await Run("settings", "names", "{date} {name}"));
        Assert.Equal("{date} {name}", (await Run("settings", "names")).Out);
        Assert.Equal(2, (await Run("settings", "names", "{what}")).Code);
        Assert.Equal((0, "", ""), await Run("settings", "skip-existing", "on"));
        Preferences.Change(to => (to.NamePattern, to.SkipExisting) = (null, false));
    }

    [Fact]
    public async Task Presets_are_kept_and_shared_with_the_window()
    {
        Assert.Equal((0, "", ""), await Run("presets", "--add", "For the shop", "--to", "webp", "--size", "50%", "--quality", "small"));
        Assert.Equal("For the shop: --to webp --quality small --size 50%", (await Run("presets")).Out);
        Assert.Equal("For the shop", Assert.Single(Preferences.Current.Presets).Name);
        Assert.Equal(0, (await Run(_samples["photo.jpg"], "--preset", "for the shop", "-o", _folder)).Code);
        using (var picture = new ImageMagick.MagickImage(In("photo.webp")))
            Assert.Equal(80u, picture.Width);
        Assert.Equal(2, (await Run("presets", "--add", "Wrong", "--to", "docy")).Code);
        Assert.Equal((0, "", ""), await Run("presets", "--remove", "For the shop"));
        Assert.Equal("", (await Run("presets")).Out);
    }

    [Fact]
    public async Task Sizes_are_known_before()
    {
        var line = Lines((await Run(_samples["photo.jpg"], "--to", "webp", "--estimate", "--json")).Out)[0];
        await Run(_samples["photo.jpg"], "--to", "webp", "-o", _folder);
        Assert.Equal(("estimated", true), (line.GetProperty("state").GetString(), line.GetProperty("isExact").GetBoolean()));
        // What becomes one has one size.
        Assert.Equal(2, Lines((await Run(_samples["song.mp3"], _samples["song.wav"], "--to", "mp3", "--estimate", "--json")).Out).Count(one => one.TryGetProperty("bytes", out _)));
        Assert.Single(Lines((await Run(_samples["song.mp3"], _samples["song.wav"], "--to", "mp3", "--join", "--estimate", "--json")).Out), one => one.TryGetProperty("bytes", out _));
        Assert.Equal(new FileInfo(In("photo.webp")).Length, line.GetProperty("bytes").GetInt64());
        Assert.Single(Directory.GetFiles(_folder)); // and nothing else was made
    }

    [Fact]
    public async Task Taking_the_location_out_of_a_jpg_leaves_its_picture_alone()
    {
        using var before = new ImageMagick.MagickImage(_samples["photo.jpg"]);
        foreach (var (more, isSame) in new (string[], bool)[] { ([], true), (["--quality", "same"], true), (["--quality", "small"], false) })
        {
            string folder = _samples.Empty();
            var (code, _, errors) = await Run([_samples["photo.jpg"], "--to", "jpg", "--remove-location", .. more, "-o", folder]);
            Assert.True(code == 0, errors);
            using var after = new ImageMagick.MagickImage(Assert.Single(Directory.GetFiles(folder)));
            Assert.Null(after.GetExifProfile()!.GetValue(ImageMagick.ExifTag.GPSLatitude));
            Assert.Equal(isSame, before.Signature == after.Signature);
        }
    }

    // Whatever the window can do, a command can do

    [Fact]
    public void Everything_in_the_window_has_a_command()
    {
        string root = Root(), table = File.ReadAllText(Path.Combine(root, "docs/FEATURES.md"));
        var labels = Directory.GetFiles(Path.Combine(root, "src/OddConverter/UI"), "*.cs").Append(Path.Combine(root, "src/OddConverter.Engine/App/Presets.cs")).SelectMany(file => Labels().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value)).Distinct().ToList();
        Assert.True(labels.Count > 50, $"Only {labels.Count} were found.");
        Assert.DoesNotContain(labels, label => !table.Contains($"\"{label}\"", StringComparison.Ordinal));
        // And the table names nothing that is not there.
        var known = _program.Commands.SelectMany(command => command.Options).Select(option => option.Name).ToHashSet();
        Assert.DoesNotContain(Regex.Matches(table, @"(?<=[`\s])--[a-z][a-z-]+").Select(match => match.Value), option => option != "--cli" && !known.Contains(option));
        Assert.DoesNotContain(Regex.Matches(table, @"oddconverter settings ([a-z][a-z-]+) ").Select(match => match.Groups[1].Value), name => Setting.All.All(setting => setting.Name != name));
        Assert.DoesNotContain(Setting.All.Select(setting => setting.Name), name => name != "folder" && !table.Contains($"settings {name} ", StringComparison.Ordinal));
        Assert.DoesNotContain(_program.Commands.Select(command => command.Name), name => name != "convert" && !table.Contains($"oddconverter {name}", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_setting_and_option_has_a_command()
    {
        // These are no choices, only what the app remembers. Presets have a command of their own.
        string[] remembered = [nameof(Preferences.LastFolder), nameof(Preferences.LastNewsSeen), nameof(Preferences.Welcomed), nameof(Preferences.LastTargets), nameof(Preferences.Presets)];
        Assert.Equal(typeof(Preferences).GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(property => property.Name).Except(remembered).Order(), Setting.All.Select(setting => setting.Property).OfType<string>().Order());
        // A new option of the engine needs one here, and in OptionsOf.
        Assert.Equal(31, typeof(Options).GetProperties().Length);
    }

    [GeneratedRegex("(?:Answer\\(|Choice\\(|Tick\\(|Labelled\\(|(?:IconButton|Setting|Opens)\\('[^']+', |= new\\()\"([^\"]+)\"")]
    private static partial Regex Labels();

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "OddConverter.sln")))
            folder = folder.Parent!;
        return folder.FullName;
    }
}
