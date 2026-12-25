using System.Globalization;
using System.Text.Json.Nodes;
using OddConverter.Services;

namespace OddConverter.Engine;

/// <summary>A setting of the app, under the name it has in a terminal.</summary>
/// <param name="Property">What it is in <see cref="Preferences"/>. Null when the system keeps it.</param>
/// <param name="Values">What it can be, in words.</param>
/// <param name="Set">Says whether it understood the value.</param>
internal sealed record Setting(string Name, string? Property, string About, string Values, Func<Preferences, string>? Get, Func<Preferences, string, bool>? Set)
{
    public static readonly IReadOnlyList<Setting> All =
    [
        new("language", nameof(Preferences.Language), "The language of the app.", "auto, or a code such as en or de.", now => now.Language, (now, value) => Languages().FirstOrDefault(code => code.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } known && (now.Language = known) == known),
        new("ui-scale", nameof(Preferences.UiScale), "How large text and controls are.", "80 to 140, in percent.", now => (now.UiScale * 100).ToString("0", CultureInfo.InvariantCulture), (now, value) =>
        {
            if (!int.TryParse(value.TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out int percent) || percent is < 80 or > 140 || percent % 10 != 0)
                return false;
            now.UiScale = percent / 100.0;
            return true;
        }),
        new("file-menu", null, "\"Convert with OddConverter\" in the right-click menu of files.", "on or off.", null, null),
        new("terminal", null, "The command oddconverter in every new terminal.", "on or off.", null, null),
        new("folder", nameof(Preferences.Folder), "Where the app saves. Here, use --output.", "original, or a folder.", now => now.Folder ?? "original", (now, value) =>
        {
            if (value == "original")
                now.Folder = null;
            else if (Directory.Exists(value))
                now.Folder = now.LastFolder = Path.GetFullPath(value);
            else
                return false;
            return true;
        }),
        Switch("remove-location", nameof(Preferences.RemoveLocation), "Always removes where a photo or video was taken, here too.", now => now.RemoveLocation, (now, on) => now.RemoveLocation = on),
        Switch("graphics-card", nameof(Preferences.UseGraphicsCard), "Lets the graphics card help with videos, here too.", now => now.UseGraphicsCard, (now, on) => now.UseGraphicsCard = on),
        Switch("open-folder", nameof(Preferences.OpenFolderWhenDone), "The app shows the new files when it is done. Here, use --show.", now => now.OpenFolderWhenDone, (now, on) => now.OpenFolderWhenDone = on),
        Switch("message", nameof(Preferences.ShowMessageWhenDone), "The app shows a small message when it is done.", now => now.ShowMessageWhenDone, (now, on) => now.ShowMessageWhenDone = on),
        Switch("check-updates", nameof(Preferences.CheckForUpdates), "The app looks for new versions by itself.", now => now.CheckForUpdates, (now, on) => now.CheckForUpdates = on),
        Switch("show-news", nameof(Preferences.ShowNewsAfterUpdate), "The app shows what is new after an update.", now => now.ShowNewsAfterUpdate, (now, on) => now.ShowNewsAfterUpdate = on),
    ];

    private static Setting Switch(string name, string property, string about, Func<Preferences, bool> get, Action<Preferences, bool> set) =>
        new(name, property, about, "on or off.", now => get(now) ? "on" : "off", (now, value) =>
        {
            if (IsOn(value) is not { } on)
                return false;
            set(now, on);
            return true;
        });

    internal static bool? IsOn(string value) => value.ToLowerInvariant() switch { "on" or "yes" or "true" => true, "off" or "no" or "false" => false, _ => null };

    /// <summary>English is in the app itself, the others are files beside it.</summary>
    private static IEnumerable<string> Languages()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Localization");
        return (Directory.Exists(folder) ? Directory.GetFiles(folder, "*.json").Select(file => Path.GetFileNameWithoutExtension(file)!) : []).Prepend("en").Prepend("auto");
    }
}

public static partial class CommandLine
{
    internal static IReadOnlyList<Setting> Settings => Setting.All;

    private static async Task<int> SettingsAsync(Asked asked, Terminal terminal, CancellationToken stop)
    {
        Preferences.Load();
        if (asked.Words.Count == 0)
        {
            var values = new List<(Setting Setting, string Value)>();
            foreach (var one in Settings)
                values.Add((one, await ValueOf(one, terminal, stop).ConfigureAwait(false)));
            if (asked.Has("--json"))
            {
                var all = new JsonObject();
                foreach (var (one, value) in values)
                    all[one.Name] = value;
                terminal.Out.WriteLine(all.ToJsonString(Readable));
            }
            else
            {
                foreach (var (one, value) in values)
                    terminal.Out.WriteLine($"{one.Name,-16} {value}");
            }

            return Done;
        }

        var setting = Settings.FirstOrDefault(setting => setting.Name == asked.Words[0]) ?? throw new UsageException($"There is no setting {asked.Words[0]}. \"oddconverter settings\" shows all of them.");
        if (asked.Words.Count == 1)
        {
            string value = await ValueOf(setting, terminal, stop).ConfigureAwait(false);
            terminal.Out.WriteLine(asked.Has("--json") ? new JsonObject { [setting.Name] = value }.ToJsonString(Readable) : value);
            return Done;
        }

        if (asked.Words.Count > 2)
            throw new UsageException("One value at a time. Put it in quotes if it has spaces.");
        string wanted = asked.Words[1];
        if (setting.Set is null)
            return Setting.IsOn(wanted) is { } on ? await AskApp(terminal, stop, setting.Name, on ? "on" : "off").ConfigureAwait(false) : throw Wrong();
        if (!setting.Set(Preferences.Current, wanted))
            throw Wrong();
        if (!Preferences.Change(_ => { }))
        {
            terminal.Errors.WriteLine($"The settings could not be saved in {AppPaths.Data}.");
            return NotAll;
        }

        return Done;

        UsageException Wrong() => new($"{setting.Name} can be {setting.Values}");
    }

    private static async Task<string> ValueOf(Setting setting, Terminal terminal, CancellationToken stop) =>
        setting.Get is { } get ? get(Preferences.Current) : (await terminal.App([setting.Name, "status"], stop).ConfigureAwait(false)) is (Done, var text) ? text.Trim() : "unknown";

    /// <summary>Lets the app do it, and passes on what it says.</summary>
    private static async Task<int> AskApp(Terminal terminal, CancellationToken stop, params string[] question)
    {
        var (code, text) = await terminal.App(question, stop).ConfigureAwait(false);
        if (text.Trim().Length > 0)
            (code == Done ? terminal.Out : terminal.Errors).WriteLine(text.Trim());
        return code;
    }

    private static Task<int> OpenAsync(Asked asked, Terminal terminal, CancellationToken stop)
    {
        var refused = new List<Refused>();
        string[] files = [.. asked.Words.SelectMany(word => Expand(word, refused)).Select(Path.GetFullPath)];
        foreach (var file in files.Where(file => !Path.Exists(file)))
            refused.Add(new(file, NoSuch));
        foreach (var (path, reason) in refused)
            terminal.Errors.WriteLine($"{path}: {reason}");
        return refused.Count > 0 ? Task.FromResult(NotAll) : AskApp(terminal, stop, ["open", .. files]);
    }

    private static Task<int> AboutAsync(Asked asked, Terminal terminal, CancellationToken stop)
    {
        (string Name, string Key, string Value)[] lines =
        [
            ("Version", "version", Version), ("Website", "website", Links.Website), ("Code", "code", Links.Code), ("Report a bug", "report", Links.Report), ("Discord", "discord", Links.Discord),
            ("Donate", "donate", Links.Donate), ("Privacy", "privacy", Links.Privacy), ("Licenses", "licenses", Links.Notices), ("Settings", "settings", AppPaths.SettingsFile), ("Logs", "logs", Log.Folder),
        ];
        if (asked.Has("--json"))
        {
            var all = new JsonObject();
            foreach (var (_, key, value) in lines)
                all[key] = value;
            terminal.Out.WriteLine(all.ToJsonString(Readable));
        }
        else
        {
            foreach (var (name, _, value) in lines)
                terminal.Out.WriteLine($"{name,-13} {value}");
        }

        return Task.FromResult(Done);
    }
}
