using System.Xml.Linq;
using OddConverter.Engine;
using OddConverter.Services;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>Settings, the right-click menu and a second start. On the thread of the windows, because these use the same settings.</summary>
public class ServiceTests
{
    /// <summary>With a data folder of its own.</summary>
    private static void In(string name, Action<string> test) => AppThread.Run(() =>
    {
        string folder = Path.Combine(AppThread.DataFolder, name);
        Directory.CreateDirectory(folder);
        AppPaths.Override = folder;
        try
        {
            test(folder);
        }
        finally
        {
            AppPaths.Override = AppThread.DataFolder;
            Preferences.Load();
        }
    });

    [Fact]
    public void Settings_come_back() => In("settings", folder =>
    {
        bool before = Preferences.Current.RemoveLocation;
        Preferences.Change(settings => settings.RemoveLocation = true);
        Assert.Contains("\"RemoveLocation\": true", File.ReadAllText(AppPaths.SettingsFile));
        File.WriteAllText(AppPaths.SettingsFile, """{ "RemoveLocation": false, "SomethingFromLater": [1, 2] }""");
        Preferences.Load();
        Assert.False(Preferences.Current.RemoveLocation);
        Preferences.Change(settings => settings.RemoveLocation = before);
        Assert.Single(Directory.GetFiles(folder), file => file.EndsWith("settings.json", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ \"UiScale\": ")]
    [InlineData("""{ "UiScale": "large" }""")]
    [InlineData("""{ "LastTargets": null, "Language": null, "LastNewsSeen": null }""")]
    public void Broken_settings_are_no_reason_to_stop(string text) => In("broken", _ =>
    {
        File.WriteAllText(AppPaths.SettingsFile, text);
        Preferences.Load();
        Preferences.Change(settings => settings.LastTargets["Image"] = "jpg");
        Assert.NotNull(Preferences.Current.Language);
        Assert.NotNull(Preferences.Current.LastNewsSeen);
    });

    [Fact]
    public void A_second_start_hands_its_files_over() => In("second", _ =>
    {
        Assert.True(SingleInstance.TryBeFirst());
        Assert.False(SingleInstance.TryBeFirst());
        var received = new System.Collections.Concurrent.BlockingCollection<string[]>();
        SingleInstance.Listen(received.Add);
        string[] files = ["/a b/ü 照片.heic", "C:\\x\\it's \"one\".mov"];
        Assert.True(SingleInstance.HandOver(files));
        Assert.True(received.TryTake(out var first, TimeSpan.FromSeconds(20)));
        Assert.Equal(files, first);
        // Many at once, as from the right-click menu.
        Parallel.For(0, 40, i => Assert.True(SingleInstance.HandOver([$"{i}.png"])));
        var rest = new List<string>();
        while (rest.Count < 40 && received.TryTake(out var more, TimeSpan.FromSeconds(20)))
            rest.AddRange(more);
        Assert.Equal(40, rest.Distinct().Count());
    });

    [Fact]
    public void The_right_click_menu_comes_and_goes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has its own.");
        In("menu", folder =>
        {
            FileMenu.Root = Path.Combine(folder, "home");
            try
            {
                Assert.False(FileMenu.IsOn);
                Assert.True(FileMenu.TrySet(true));
                Assert.True(FileMenu.IsOn);
                var files = Directory.GetFiles(FileMenu.Root, "*", SearchOption.AllDirectories);
                Assert.NotEmpty(files);
                foreach (var file in files.Where(file => file.EndsWith("plist", StringComparison.Ordinal) || file.EndsWith("wflow", StringComparison.Ordinal)))
                    XDocument.Load(file);
                Assert.True(FileMenu.TrySet(true));
                Assert.True(FileMenu.TrySet(false));
                Assert.False(FileMenu.IsOn);
                Assert.Empty(Directory.GetFiles(FileMenu.Root, "*", SearchOption.AllDirectories));
                Assert.True(FileMenu.TrySet(false));
            }
            finally
            {
                FileMenu.Root = null;
            }
        });
    }

    [Theory]
    [InlineData("/bin/zsh", ".zshrc")]
    [InlineData("/usr/bin/fish", ".config/fish/conf.d/oddconverter.fish")]
    [InlineData("/bin/sh", ".profile")]
    public void The_command_for_terminals_comes_and_goes(string shell, string read)
    {
        string? before = Environment.GetEnvironmentVariable("SHELL");
        In("terminal-" + Path.GetFileName(shell), folder =>
        {
            (TerminalCommand.Root, TerminalCommand.QuestionOfTests) = (folder, null);
            Environment.SetEnvironmentVariable("SHELL", shell);
            try
            {
                if (OperatingSystem.IsMacOS())
                    read = read.Replace("shrc", "profile", StringComparison.Ordinal); // a terminal there is a login
                string own = Path.Combine(folder, read);
                Directory.CreateDirectory(Path.GetDirectoryName(own)!);
                File.WriteAllText(own, "alias ll='ls -l'"); // without a line end, as some have it
                Assert.Null(TerminalCommand.Question);
                TerminalCommand.MakeCommand(); // what the first start does, without touching the file of the shell
                Assert.False(TerminalCommand.IsOn);
                Assert.Equal("alias ll='ls -l'", File.ReadAllText(own));
                Assert.Equal("~/" + read, TerminalCommand.Question?.Replace('\\', '/'));
                Assert.True(TerminalCommand.TrySet(true));
                Assert.True(TerminalCommand.TrySet(true));
                Assert.True(TerminalCommand.IsOn);
                Assert.Equal(2, File.ReadAllLines(own).Length);
                Assert.Null(TerminalCommand.Question);
                Assert.Contains("--cli", File.ReadAllText(TerminalCommand.Script), StringComparison.Ordinal);
                Assert.True(TerminalCommand.TrySet(false));
                Assert.False(TerminalCommand.IsOn);
                Assert.Equal("alias ll='ls -l'", File.ReadAllText(own).TrimEnd());
                // Something else with this name stays as it is.
                File.WriteAllText(TerminalCommand.Script, "mine");
                Assert.False(TerminalCommand.TrySet(true));
                Assert.True(TerminalCommand.TrySet(false));
                Assert.Equal("mine", File.ReadAllText(TerminalCommand.Script));
            }
            finally
            {
                TerminalCommand.Root = null;
                Environment.SetEnvironmentVariable("SHELL", before);
            }
        });
    }

    /// <summary>The first choice is what someone gets who only presses Convert.</summary>
    [Fact]
    public void Every_target_has_choices_that_make_sense()
    {
        foreach (var format in Formats.All)
            foreach (var kind in Enum.GetValues<Kind>())
            {
                var choices = Preset.For(kind, format);
                Assert.Equal(choices.Count, choices.Select(choice => choice.Name).Distinct().Count());
                Assert.True(choices.Count == 0 || !choices[0].AsksSize);
                foreach (var choice in choices.Where(choice => choice.Name.Contains("Discord")))
                    Assert.Equal(10_000_000, choice.Apply(new Options()).MaxBytes);
            }
    }
}
