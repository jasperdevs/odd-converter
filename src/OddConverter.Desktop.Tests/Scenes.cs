using System.Text;
using System.Windows;
using ImageMagick;
using ImageMagick.Drawing;
using OddConverter.Engine;
using OddConverter.Services;
using OddConverter.UI;
using OddSnap.Services;
using OddSnap.UI;

namespace OddConverter.WindowTests;

/// <summary>Every window in every state worth looking at, with files made for it. Both versions of the app are tested with these.</summary>
internal static class Scenes
{
    public static readonly string[] Names = ["Start", "Empty", "Files", "Options", "Damaged", "Working", "Done", "Message", "Settings", "Search", "Converting", "About", "Narrow", "WhatsNew", "Sure", "Three", "Crop", "Compare", "Zoom", "Joined", "Cut", "Sound", "Pages", "Name"];

    /// <param name="wait">Lets the windows work until this is true.</param>
    public static Window Open(string name, Action<Func<bool>> wait)
    {
        Preferences.Change(to => (to.Folder, to.LastTargets, to.ShowMessageWhenDone) = (null, [], false));
        string folder = Path.Combine(AppPaths.Data, "files");
        Directory.CreateDirectory(folder);
        switch (name)
        {
            case "Start":
                return Shown(new StartWindow());
            case "Search":
                var searched = Shown(new SettingsWindow());
                searched.SearchForTest("menu");
                return searched;
            case "Settings" or "Converting" or "About" or "Narrow":
                var settings = Shown(new SettingsWindow());
                settings.Pages[name switch { "Converting" => 1, "About" => 2, _ => 0 }].IsChecked = true;
                if (name == "Narrow")
                    settings.Width = settings.MinWidth;
                return settings;
            case "Crop" or "Compare" or "Zoom" or "Cut" or "Sound" or "Pages":
                return One(name, folder, wait);
            case "Name":
                return Shown(new NameWindow("JPG, 1920 px"));
            case "Message":
                return DoneMessage.Show("40 converted, 2 not converted, 1.2 GB smaller", () => { });
            case "WhatsNew":
                return Shown(new WhatsNewWindow([new("New", IsHeading: true), new("Your photos of an iPhone become JPGs that everyone can open.", "HEIC."), new("Type a size, and the file fits.", "Make it fit."), new("Fixed", IsHeading: true), new("A folder with thousands of files opens at once.")]));
            case "Sure":
                var dialog = (Window)Activator.CreateInstance(typeof(ThemedConfirmDialog), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, ["Stop converting?", "Files that are done stay. The others are not converted.", "Stop", "Keep going", true], null)!;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                return Shown(dialog);
        }

        var window = new MainWindow();
        if (name == "Three") // for the picture of all three systems, see scripts/site/pictures.py
#if WINDOWS
            window.Height = 603;
#else
            window.Height = SystemLook.IsMac ? 538 : 556; // GNOME adds its title bar
#endif
        Shown(window);
        if (name == "Empty")
            return window;
        window.Add(name switch
        {
            "Files" => [Photo(folder, "Holiday 01.jpg", 900), Photo(folder, "Holiday 02.jpg", 700), Photo(folder, "Recipe.png", 800), Film(folder, "Birthday party.mov", 84), Film(folder, "A very long name of a video that somebody downloaded from somewhere, final version (2).mkv", 612), Text(folder, "Budget.csv", "Month;Rent\nMay;800\n")],
            "Three" => [Photo(folder, "Beach.jpg", 2400), Photo(folder, "Mountains.jpg", 2000), Photo(folder, "Red panda.jpg", 1800), Film(folder, "Birthday party.mov", 65_700), Text(folder, "Budget.csv", string.Concat(Enumerable.Repeat("Month;Rent\nMay;800\n", 900)))],
            "Joined" => [Photo(folder, "Page 2.jpg", 900), Photo(folder, "Page 1.jpg", 800), Photo(folder, "Page 3.jpg", 700)],
            "Options" => [Film(folder, "Birthday party.mov", 84), Photo(folder, "Holiday 01.jpg", 900)],
            "Damaged" => [Photo(folder, "Holiday 01.jpg", 900), Text(folder, "Notes.xyz", "?"), Text(folder, "Empty.jpg", "")],
            _ => [Photo(folder, "Holiday 01.jpg", 900), Photo(folder, "Photo ελληνικά 日本.jpg", 700), Text(folder, "Broken.jpg", "\u00FF\u00D8\u00FF\u00E0 this is no picture"), Photo(folder, "Small.png", 200)],
        });
        wait(() => !window.IsBusy);
        wait(() => !window.Groups.Any(group => group.IsGuessing));
        switch (name)
        {
            case "Options":
                foreach (var group in window.Groups)
                    group.OpenMore();
                break;
            case "Joined":
                window.Groups[0].Choose(Formats.Pdf);
                wait(() => !window.Groups[0].IsGuessing);
                break;
            case "Working":
                window.ShowForTest([0.35, 0, 1, 0]);
                break;
            case "Done":
                _ = window.ConvertForTest();
                wait(() => !window.IsBusy);
                break;
        }

        return window;
    }

    /// <summary>One file by itself.</summary>
    private static EditWindow One(string name, string folder, Action<Func<bool>> wait)
    {
        // Without FFmpeg there are no videos to look at. Other tests see to it that it is there.
        if (name is "Cut" or "Sound" && !Ffmpeg.IsReady)
            name = "Crop";
        string file = name switch
        {
            "Cut" => Real(folder, "Skate park.mp4", ["-f", "lavfi", "-i", "testsrc2=size=960x540:rate=30:duration=12", "-f", "lavfi", "-i", "sine=frequency=300:duration=12", "-pix_fmt", "yuv420p"]),
            "Sound" => Real(folder, "Interview.mp3", ["-f", "lavfi", "-i", "aevalsrc=sin(2*PI*220*t)*abs(sin(t))*abs(sin(3.7*t)):duration=95"]),
            "Pages" => Pdf(folder),
            _ => Photo(folder, "Holiday 01.jpg", 900),
        };
        var source = Source.Open(file);
        var (target, edit) = name switch
        {
            "Cut" => (Formats.Mp4, new Edit { Start = TimeSpan.FromSeconds(2.5), End = TimeSpan.FromSeconds(9) }),
            "Sound" => (Formats.Mp3, new Edit { End = TimeSpan.FromSeconds(60) }),
            "Pages" => (Formats.Pdf, Edit.None),
            "Crop" => (Formats.Jpg, new Edit { Crop = Crop.Parse("4:5") }),
            _ => (Formats.Jpg, Edit.None),
        };
        var window = Shown(new EditWindow(new FileItem(source) { Edit = edit, Pages = name == "Pages" ? "1-2" : null }, Formats.TargetsOf(source), target, (_, _) => new Options { Quality = Quality.Small }));
        wait(() => window.IsReadyForTest);
        if (name is "Compare" or "Zoom")
        {
            window.CompareForTest();
            wait(() => window.IsReadyForTest && window.ViewForTest.Result is not null);
            window.ViewForTest.Zoom(name == "Zoom");
        }

        return window;
    }

    private static string Real(string folder, string name, string[] arguments)
    {
        string path = Path.Combine(folder, name);
        if (!File.Exists(path))
            Ffmpeg.Run([.. arguments, path], null, default);
        return path;
    }

    private static string Pdf(string folder)
    {
        string path = Path.Combine(folder, "Photo album.pdf");
        if (File.Exists(path))
            return path;
        var jobs = new[] { Photo(folder, "Holiday 01.jpg", 900), Photo(folder, "Holiday 02.jpg", 700), Photo(folder, "Recipe.png", 800) }.Select(file => new Job(Source.Open(file), Formats.Pdf, new Options { FileName = "Photo album.pdf", Folder = folder })).ToList();
        Conversion.RunAsync(jobs).GetAwaiter().GetResult();
        return path;
    }

    private static T Shown<T>(T window) where T : Window
    {
        window.Show();
        return window;
    }

    private static string Photo(string folder, string name, uint size)
    {
        string path = Path.Combine(folder, name);
        if (File.Exists(path))
            return path;
        using var picture = new MagickImage("plasma:tomato-steelblue", size, size * 2 / 3);
        picture.Write(path);
        return path;
    }

    /// <summary>Only the beginning of a video, which is all that the window looks at before it converts.</summary>
    private static string Film(string folder, string name, int megabytes)
    {
        string path = Path.Combine(folder, name);
        using var file = File.Create(path);
        file.Write(name.EndsWith(".mkv", StringComparison.Ordinal) ? [0x1A, 0x45, 0xDF, 0xA3, .. Encoding.ASCII.GetBytes("....matroska")] : [0, 0, 0, 20, .. Encoding.ASCII.GetBytes("ftypqt  ....qt  ")]);
        file.SetLength(megabytes * 1000L);
        return path;
    }

    private static string Text(string folder, string name, string text)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text));
        return path;
    }
}
