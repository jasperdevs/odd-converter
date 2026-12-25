using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OddConverter.Engine;
using OddConverter.Services;
using Xunit;

namespace OddConverter.Tests;

[Collection("Settings")]
public sealed partial class CommandLineTests : IDisposable
{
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

    internal static Task<(int Code, string Out, string Errors)> Run(params string[] arguments) => Run(null, arguments);

    private static async Task<(int Code, string Out, string Errors)> Run(Terminal? like, params string[] arguments)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        int code = await CommandLine.RunAsync(arguments, (like ?? new Terminal(TextReader.Null, output, errors)) with { Out = output, Errors = errors }, default);
        return (code, output.ToString().Trim(), errors.ToString().Trim());
    }

    [Fact]
    public async Task Converts_and_says_what_it_made()
    {
        var good = await Run(_samples["photo.jpg"], _samples["clear.png"], "--to", "webp", "-o", _folder, "--size=50");
        Assert.Equal((0, ""), (good.Code, good.Errors));
        Assert.Equal([In("clear.webp"), In("photo.webp")], good.Out.Split(Environment.NewLine).Order());
        Assert.True(File.Exists(In("photo.webp")));
        // The same with the word for it, and quietly.
        Assert.Equal((0, "", ""), await Run("convert", _samples["photo.jpg"], "--to", "png", "-q", "-o", _folder));
        Assert.True(File.Exists(In("photo.png")));
        // In a terminal the sizes are there too.
        Assert.Matches(@"photo\.bmp  \S+ \w+ → \S+ \w+$", (await Run(new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null) { ShowsOut = true }, _samples["photo.jpg"], "--to", "bmp", "-o", _folder)).Out);
    }

    [Fact]
    public async Task Ends_with_what_happened()
    {
        Assert.Equal(1, (await Run(_samples["photo.jpg"], _samples["nothing.jpg"], "-o", _folder)).Code);
        Assert.Equal(1, (await Run("", _samples["clear.png"], "--to", "jpg", "-o", _folder)).Code);
        Assert.True(File.Exists(In("clear.jpg")));
        foreach (var wrong in (string[][])[[], ["--to", "jpg"], [_samples["photo.jpg"], "--to", "docx"], [_samples["photo.jpg"], "--oops"], [_samples["photo.jpg"], "-to", "webp"], [_samples["photo.jpg"], "--quality"], [_samples["photo.jpg"], "--output="],
                     [_samples["photo.jpg"], "--quality", "101"], [_samples["photo.jpg"], "--fit", "much"], [_samples["photo.jpg"], "--codec", "x"], [_samples["photo.jpg"], "--json=yes"], [_samples["photo.jpg"], "--as-is", "--size", "100"], [_samples["photo.jpg"], "-", "--to", "png"], ["-", "--to", "png"]])
        {
            var (code, text, errors) = await Run(wrong);
            Assert.Equal((2, ""), (code, text));
            Assert.NotEmpty(errors);
        }

        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        Assert.Equal(130, await CommandLine.RunAsync([_samples["photo.jpg"], "--to", "webp", "-o", _folder], new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null), stopped.Token));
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
        Assert.Equal((2, "older"), (refused.Code, File.ReadAllText(own)));
        Assert.Contains("--yes", refused.Errors, StringComparison.Ordinal);
        Assert.Equal(own, (await Run(_samples["clear.png"], "-o", own, "--force")).Out);
        Assert.StartsWith("ÿØÿ", File.ReadAllText(own, Encoding.Latin1), StringComparison.Ordinal);
        Assert.Equal(2, (await Run(_samples["clear.png"], "-o", In("a.jpg"), "--to", "png")).Code);
        Assert.Equal(2, (await Run(_samples["clear.png"], "-o", In("a.docx"))).Code);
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
        async Task<(int Code, byte[] Bytes, string Errors)> Pipe(byte[] sent, bool shows, params string[] arguments)
        {
            var received = new MemoryStream();
            var (code, text, errors) = await Run(new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null) { In = () => new MemoryStream(sent), OutBytes = () => received, ShowsOut = shows }, arguments);
            Assert.Equal("", text);
            return (code, received.ToArray(), errors);
        }

        byte[] picture = File.ReadAllBytes(_samples["clear.png"]);
        var jpg = await Pipe(picture, false, "-", "--to", "jpg");
        Assert.Equal(0, jpg.Code);
        Assert.Equal([0xFF, 0xD8, 0xFF], jpg.Bytes[..3]);
        Assert.Equal((2, 0), (await Pipe(picture, true, "-", "--to", "jpg")) is var seen ? (seen.Code, seen.Bytes.Length) : default);
        var table = await Pipe("a,b\n1,2\n"u8.ToArray(), true, "-", "--from", "csv", "--to", "json");
        Assert.Equal("""[{"a":1,"b":2}]""", Regex.Replace(Encoding.UTF8.GetString(table.Bytes), @"\s", ""));
        Assert.Equal(1, (await Pipe("a,b\n1,2\n"u8.ToArray(), false, "-", "--to", "json")).Code);
        Assert.Equal(1, (await Pipe([], false, "-", "--to", "json")).Code);
        Assert.Equal([0xFF, 0xD8, 0xFF], (await Pipe([], false, _samples["clear.png"], "--to", "jpg", "-o", "-")).Bytes[..3]);
        // Small enough already: then it is the file as it was, and not nothing.
        Assert.Equal(picture, (await Pipe(picture, false, "-", "--to", "png", "--fit", "10MB")).Bytes);
        Assert.Equal(0, (await Run(new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null) { In = () => new MemoryStream(picture) }, "-", "-o", In("piped.webp"))).Code);
        Assert.True(File.Exists(In("piped.webp")));
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetTempPath(), $"oddconverter-{Environment.ProcessId}-*"), folder => File.Exists(Path.Combine(folder, "pipe")));
    }

    [Fact]
    public async Task Knows_wildcards_and_folders()
    {
        Directory.CreateDirectory(In("deep/er"));
        foreach (var place in (string[])["a.png", "b.png", "c.txt", "deep/d.png", "deep/er/e.png"])
            File.Copy(_samples["clear.png"], In(place));
        async Task<string> Made(params string[] arguments) => string.Join(' ', (await Run([.. arguments, "--to", "jpg", "--dry-run", "--json"])) is var (_, text, _) ? JsonDocument.Parse(text).RootElement.GetProperty("files").EnumerateArray().Select(file => Path.GetFileNameWithoutExtension(file.GetProperty("source").GetString())) : []);
        Assert.Equal("a b", await Made(In("*.png")));
        Assert.Equal("a", await Made(In("?.png"), In("b.png")) is var both && both == "a b" ? "a" : both);
        Assert.Equal("d", await Made(In("*/*.png")));
        Assert.Equal("a b d e", string.Join(' ', (await Made(In("**/*.png"))).Split(' ').Order()));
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
        var (code, text, _) = await Run(_samples["clear.png"], In("empty.png"), "--to", "jpg", "-o", _folder, "--json");
        var root = JsonDocument.Parse(text).RootElement;
        Assert.Equal((1, 1, 1), (code, root.GetProperty("converted").GetInt32(), root.GetProperty("failed").GetInt32()));
        var good = root.GetProperty("files")[0];
        Assert.Equal(("converted", "png", "jpg", In("clear.jpg")), (good.GetProperty("state").GetString(), good.GetProperty("from").GetString(), good.GetProperty("to").GetString(), good.GetProperty("files")[0].GetString()));
        Assert.Equal(new FileInfo(In("clear.jpg")).Length, good.GetProperty("size").GetInt64());
        Assert.Equal("empty", root.GetProperty("files")[1].GetProperty("problem").GetString());
        // What got lost is said, even quietly.
        Assert.Contains("left out", (await Run(In("lost.json"), "--to", "toml", "--quiet")).Errors, StringComparison.Ordinal);
        Assert.True(JsonDocument.Parse((await Run(In("lost.json"), "--to", "toml", "--json")).Out).RootElement.GetProperty("files")[0].GetProperty("isLoss").GetBoolean());
        foreach (var command in (string[][])[["formats"], ["formats", _samples["photo.jpg"]], ["settings"], ["settings", "language"], ["about"]])
            Assert.NotNull(JsonDocument.Parse((await Run([.. command, "--json"])).Out));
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
        var app = new Terminal(TextReader.Null, TextWriter.Null, TextWriter.Null) { App = (question, _) => { asked.Add(string.Join(' ', question)); return Task.FromResult((0, "on")); } };
        await Run(app, "settings", "file-menu", "on");
        await Run(app, "settings", "terminal", "off");
        await Run(app, "update", "--dry-run");
        await Run(app, "update");
        await Run(app, "news", "1.0.0");
        await Run(app, "open", _folder);
        Assert.Equal(["file-menu on", "terminal off", "update check", "update install", "news 1.0.0", "open " + _folder], asked);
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

    [Fact]
    public async Task Every_command_has_help_that_fits_and_examples_that_are_understood()
    {
        Assert.Matches(@"^OddConverter \d+\.\d+\.\d+", (await Run("--version")).Out);
        Assert.Contains("HEIC", (await Run("formats")).Out, StringComparison.Ordinal);
        Assert.Contains("png", (await Run("formats", _samples["photo.jpg"])).Out, StringComparison.Ordinal);
        foreach (var arguments in CommandLine.Commands.Select(command => (string[])[command.Name, "--help"]).Append(["--help"]))
        {
            var (code, text, errors) = await Run(arguments);
            Assert.Equal((0, ""), (code, errors));
            Assert.Contains("Examples", text, StringComparison.Ordinal);
            Assert.All(text.Split(Environment.NewLine), line => Assert.True(line.Length <= 80 || line.Contains("completions", StringComparison.Ordinal), line));
        }

        foreach (var command in CommandLine.Commands)
        {
            Assert.NotEmpty(command.Examples);
            Assert.All(command.Examples, example => Assert.All(Regex.Matches(example, @"(?<=\s)--?[a-z][a-z-]*").Select(match => match.Value), option => Assert.Contains(command.Options, one => one.Name == option || one.Short == option)));
        }
    }

    [Theory]
    [InlineData("bash", "bash", "-n")]
    [InlineData("zsh", "zsh", "-n")]
    [InlineData("fish", "fish", "-n")]
    [InlineData("powershell", "pwsh", null)]
    public async Task Completions_are_well_made(string shell, string program, string? check)
    {
        var (code, script, _) = await Run("completions", shell);
        Assert.Equal(0, code);
        Assert.DoesNotContain('\r', script);
        Assert.Contains("--remove-location".TrimStart(shell == "fish" ? '-' : ' '), script, StringComparison.Ordinal);
        string file = In("completions." + (shell == "powershell" ? "ps1" : shell));
        File.WriteAllText(file, script);
        if (shell == "bash" && OperatingSystem.IsWindows())
            return; // that is the one of WSL, which has files of its own
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in check is not null ? [check, file] : (string[])["-NoProfile", "-NonInteractive", "-Command", $". '{file}'; $found = (TabExpansion2 'oddconverter a.heic --to jp' 27).CompletionMatches.CompletionText; if ($found -notcontains 'jpg') {{ throw $found }}"])
            info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info)!;
            string errors = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, errors);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // This shell is not here. The others are tried on the other systems.
        }
    }

    [Fact]
    public void The_window_writes_commands_that_mean_the_same()
    {
        var source = Source.Open(_samples["photo.jpg"]);
        var options = new Options { MaxBytes = 10_000_000, Quality = Quality.Small, MaxPixels = 1080, RemoveLocation = true, RemoveDetails = true, OnePdf = false, Codec = VideoCodec.H265, Fps = 30, RemoveSound = true, SoundBitrate = 128, Folder = _folder };
        string command = CommandLine.Write([source], Formats.Pdf, options, new Preferences());
        foreach (var part in (string[])["--to pdf", "--fit 10000000B", "--quality small", "--size 1080", "--remove-location", "--remove-details", "--separate-pdfs", "--codec h265", "--fps 30", "--no-sound", "--sound-bitrate 128", "--output"])
            Assert.Contains(part, command, StringComparison.Ordinal);
        Assert.EndsWith("--to jpg", CommandLine.Write([source], Formats.Jpg, new Options(), new Preferences()), StringComparison.Ordinal);
        Assert.EndsWith("--keep-location", CommandLine.Write([source], Formats.Jpg, new Options(), new Preferences { RemoveLocation = true }), StringComparison.Ordinal);
        Assert.Contains("--as-is", CommandLine.Write([source], Formats.Mkv, new Options { Goal = VideoGoal.KeepAsIs }, new Preferences()), StringComparison.Ordinal);
    }

    // Whatever the window can do, a command can do

    [Fact]
    public void Everything_in_the_window_has_a_command()
    {
        string root = Root(), table = File.ReadAllText(Path.Combine(root, "docs/COMMAND-LINE.md"));
        var labels = Directory.GetFiles(Path.Combine(root, "src/OddConverter/UI"), "*.cs").Append(Path.Combine(root, "src/OddConverter/Services/Presets.cs")).SelectMany(file => Labels().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value)).Distinct().ToList();
        Assert.True(labels.Count > 50, $"Only {labels.Count} were found.");
        Assert.DoesNotContain(labels, label => !table.Contains($"\"{label}\"", StringComparison.Ordinal));
        // And the table names nothing that is not there.
        var known = CommandLine.Commands.SelectMany(command => command.Options).Select(option => option.Name).ToHashSet();
        Assert.DoesNotContain(Regex.Matches(table, @"(?<=[`\s])--[a-z][a-z-]+").Select(match => match.Value), option => option != "--cli" && !known.Contains(option));
        Assert.DoesNotContain(Regex.Matches(table, @"oddconverter settings ([a-z][a-z-]+) ").Select(match => match.Groups[1].Value), name => CommandLine.Settings.All(setting => setting.Name != name));
        Assert.DoesNotContain(CommandLine.Settings.Select(setting => setting.Name), name => name != "folder" && !table.Contains($"settings {name} ", StringComparison.Ordinal));
        Assert.DoesNotContain(CommandLine.Commands.Select(command => command.Name), name => name != "convert" && !table.Contains($"oddconverter {name}", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_setting_and_option_has_a_command()
    {
        // These are no choices, only what the app remembers.
        string[] remembered = [nameof(Preferences.LastFolder), nameof(Preferences.LastNewsSeen), nameof(Preferences.AskedAboutFileMenu), nameof(Preferences.LastTargets)];
        Assert.Equal(typeof(Preferences).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Select(property => property.Name).Except(remembered).Order(), CommandLine.Settings.Select(setting => setting.Property).OfType<string>().Order());
        // A new option of the engine needs one here, and in OptionsOf.
        Assert.Equal(18, typeof(Options).GetProperties().Length);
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
