using System.Globalization;
using Odd.Commands;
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
        new("names", nameof(Preferences.NamePattern), "What the app calls new files. Here, use --name.", "original, or a pattern such as {name}-small, {number} or {date}.", now => now.NamePattern ?? "original", (now, value) =>
        {
            if (value != "original" && Names.Check(value) is not null)
                return false;
            now.NamePattern = value is "original" or "{name}" or "" ? null : value;
            return true;
        }),
        Switch("skip-existing", nameof(Preferences.SkipExisting), "The app leaves out files that were converted before. Here, use --skip-existing.", now => now.SkipExisting, (now, on) => now.SkipExisting = on),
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

internal static partial class Commands
{
    private static async Task SettingsAsync(Run run, AskApp app)
    {
        Preferences.Load();
        if (run.Words.Count == 0)
        {
            foreach (var one in Setting.All)
                run.Result(new(one.Name, await ValueOf(one, run, app).ConfigureAwait(false)), Plain.NameAndValue, now => $"{now.Name,-16} {now.Value,-9} {one.About} {one.Values}");
            return;
        }

        var setting = Setting.All.FirstOrDefault(setting => setting.Name == run.Words[0]) ?? throw new Mistake($"There is no setting {run.Words[0]}. \"oddconverter settings\" shows all of them.");
        if (run.Words.Count == 1)
        {
            run.Result(new(setting.Name, await ValueOf(setting, run, app).ConfigureAwait(false)), Plain.NameAndValue, now => now.Value);
            return;
        }

        string wanted = run.Words[1];
        var wrong = new Mistake($"{setting.Name} can be {setting.Values}");
        if (setting.Set is null)
            await TellAsync(run, app, setting.Name, (Setting.IsOn(wanted) ?? throw wrong) ? "on" : "off").ConfigureAwait(false);
        else if (!setting.Set(Preferences.Current, wanted))
            throw wrong;
        else if (!Preferences.Change(_ => { }))
            throw new NotDone($"The settings could not be saved in {AppPaths.Data}.");
    }

    private static async Task<string> ValueOf(Setting setting, Run run, AskApp app) =>
        setting.Get is { } get ? get(Preferences.Current) : await app([setting.Name, "status"], run.Stop).ConfigureAwait(false) is (0, var text) ? text.Trim() : "unknown";

    private static async Task OpenAsync(Run run, AskApp app)
    {
        var files = run.Files().Select(Path.GetFullPath).ToLookup(Path.Exists);
        foreach (var file in files[false])
            run.Fail(file, NoSuch.ToString());
        if (files[true].Any() || run.Words.Count == 0)
            await TellAsync(run, app, ["open", .. files[true]]).ConfigureAwait(false);
    }

    private static Task About(Run run)
    {
        foreach (var (name, value) in new[]
                 {
                     ("version", Version), ("website", Links.Website), ("code", Links.Code), ("report", Links.Report), ("discord", Links.Discord), ("donate", Links.Donate),
                     ("privacy", Links.Privacy), ("licenses", Links.Notices), ("settings", AppPaths.SettingsFile), ("logs", Log.Folder),
                 })
            run.Result(new(name, value), Plain.NameAndValue, one => $"{one.Name,-9} {one.Value}");
        return Task.CompletedTask;
    }
}
