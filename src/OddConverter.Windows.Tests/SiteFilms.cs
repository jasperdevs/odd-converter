using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OddConverter.Services;
using OddConverter.UI;
using Windows.UI.ViewManagement;
using Xunit;
using Color = Windows.UI.Color;

namespace OddConverter.Windows.Tests;

/// <summary>
/// Pictures of the app at work, for the website. scripts/site/films.py makes the files, starts this, and turns what it
/// saves into films. Everything in them is the real app that converts real files.
/// </summary>
public class SiteFilms
{
    private const double Scale = 2.5;
    private static readonly string? Folder = Environment.GetEnvironmentVariable("ODDCONVERTER_SITE_FILMS");

    private static readonly string[] Only = (Environment.GetEnvironmentVariable("ODDCONVERTER_SITE_FILMS_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);

    private readonly List<object> _shots = [];
    private string _film = "";
    private Window _window = null!;

    [Fact]
    public void Films()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(Folder), "Only for scripts/site/films.py.");
        Exception? problem = null;
        WindowLookTests.Windows.Value.Invoke(() =>
        {
            try { All(); }
            catch (Exception ex) { problem = ex; }
        });
        Assert.Null(problem);
    }

    private void All()
    {
        // The blue that Windows comes with.
        UISettings.Instead = type => type switch
        {
            UIColorType.AccentDark3 => Rgb(0x001A68), UIColorType.AccentDark2 => Rgb(0x003E92), UIColorType.AccentDark1 => Rgb(0x0067C0),
            UIColorType.AccentLight1 => Rgb(0x0091F8), UIColorType.AccentLight2 => Rgb(0x4CC2FF), UIColorType.AccentLight3 => Rgb(0x99EBFF),
            _ => Rgb(0x0078D4),
        };
        WindowLookTests.SetTheme(dark: false);

        Film("hero", () =>
        {
            var window = Main();
            Shot("empty");
            Add(window, "Birthday party.mov", "IMG_2041.heic", "IMG_2042.heic", "IMG_2043.heic", "Voice memo.wav");
            var preset = Lists(window, 0)[1];
            Shot("files", preset);
            Open("presets", preset, 2);
            preset.SelectedIndex = 2;
            Shot("discord", Button(window, "Convert"));
            Convert(window);
            Shot("done", Button(window, "Show in folder"));
        });
        Film("pictures", () =>
        {
            var window = Main();
            Add(window, "IMG_2041.heic", "IMG_2042.heic", "IMG_2043.heic", "Poster.svg", "Scan.tif");
            var target = Lists(window, 0)[0];
            Shot("files", target);
            Open("formats", target, 1);
            target.SelectedIndex = 1;
            Shot("chosen", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("menu", () => // what follows after the menu, which films.py draws
        {
            var window = Main();
            Add(window, "IMG_2041.heic", "IMG_2042.heic", "IMG_2043.heic");
            Shot("files", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("fit", () =>
        {
            var window = Main();
            Add(window, "Birthday party.mov");
            var preset = Lists(window, 0)[1];
            Shot("files", preset);
            Open("presets", preset, 3);
            preset.SelectedIndex = 3;
            WindowLookTests.Pump(200);
            var size = Find<Wpf.Ui.Controls.TextBox>(window.Groups[0].View).First();
            Shot("size", size);
            foreach (var typed in (string[])["", "2", "25", "25 ", "25 M", "25 MB"])
            {
                size.Text = typed;
                Shot("typed" + typed.Length, Button(window, "Convert"));
            }

            Convert(window);
            Shot("done");
        });
        Film("folders", () =>
        {
            var window = Main();
            Shot("empty");
            Add(window, "Summer");
            Shot("files", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("copy", () =>
        {
            var window = Main();
            Add(window, "Lecture 01.mkv", "Lecture 02.mkv", "Lecture 03.mkv");
            Shot("files", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("reasons", () =>
        {
            var window = Main();
            Add(window, "IMG_2041.heic", "IMG_2042.heic", "Half downloaded.png", "Logo.png", "Scan.tif");
            Shot("files", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("video", () =>
        {
            var window = Main();
            Add(window, "Birthday party.mov");
            var more = Button(window, "More options");
            Shot("files", more);
            window.Groups[0].OpenMore();
            WindowLookTests.Pump(300);
            var height = Lists(window, 0)[2];
            Shot("more", height);
            Open("heights", height, 4);
            height.SelectedIndex = 4;
            var noSound = Find<CheckBox>(window.Groups[0].View).First();
            Shot("height", noSound);
            noSound.IsChecked = true;
            Shot("quiet");
        });
        Film("sound", () =>
        {
            var window = Main();
            Add(window, "Concert.mp4", "Interview.flac", "Voice memo.wav");
            var target = Lists(window, 0)[0];
            Shot("files", target);
            int mp3 = target.Items.Cast<object>().ToList().FindIndex(item => ((item as ComboBoxItem)?.Content ?? item).ToString()!.Contains("MP3", StringComparison.Ordinal));
            Open("formats", target, mp3);
            target.SelectedIndex = mp3;
            Shot("mp3", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("pdf", () =>
        {
            var window = Main();
            Add(window, "Tickets.pdf", "Page 1.jpg", "Page 2.jpg", "Page 3.jpg");
            var target = Lists(window, 1)[0];
            Shot("files", target);
            int pdf = target.Items.Cast<object>().ToList().FindIndex(item => ((item as ComboBoxItem)?.Content ?? item).ToString()!.Contains("PDF", StringComparison.Ordinal));
            Open("formats", target, pdf);
            target.SelectedIndex = pdf;
            Shot("pdf", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("tables", () =>
        {
            var window = Main();
            Add(window, "Budget.csv", "Settings.yaml");
            var target = Lists(window, 0)[0];
            Shot("files", target);
            Open("formats", target, 1);
            target.SelectedIndex = 1;
            Shot("chosen", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("animations", () =>
        {
            var window = Main();
            Add(window, "Dancing cat.gif", "Loading.webp");
            var target = Lists(window, 0)[0];
            Shot("files", target);
            Open("formats", target, 0);
            Shot("chosen", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("location", () =>
        {
            var settings = new SettingsWindow { MinHeight = 0, Width = 600, Height = 420 };
            _window = settings;
            settings.Show();
            settings.Pages[1].IsChecked = true;
            WindowLookTests.Pump(400);
            var toggle = Find<ToggleButton>(_window).Where(button => button.GetType().Name == "ToggleSwitch").ElementAt(0);
            toggle.BringIntoView(new Rect(0, -120, 40, 300));
            Shot("off", toggle);
            toggle.IsChecked = true;
            Shot("on");
            toggle.IsChecked = false;
        });
        WindowLookTests.SetTheme(dark: true);
        Film("dark", () =>
        {
            var window = Main();
            Add(window, "IMG_2041.heic", "IMG_2042.heic", "Birthday party.mov");
            Shot("files");
        });
    }

    private void Film(string name, Action play)
    {
        if (Only.Length > 0 && !Only.Contains(name))
            return;
        _film = name;
        _shots.Clear();
        Preferences.Change(to => (to.AskedAboutFileMenu, to.Folder, to.LastTargets) = (true, null, []));
        Preferences.Current.ShowMessageWhenDone = false;
        play();
        _window.Close();
        WindowLookTests.Pump(50);
        File.WriteAllText(Path.Combine(Folder!, name + ".json"), JsonSerializer.Serialize(_shots));
    }

    private MainWindow Main()
    {
        // As small as it gets, so its words can be read in a picture on a phone.
        var window = new MainWindow { Width = _film == "hero" ? 640 : 600, Height = _film == "hero" ? 510 : 420 };
        _window = window;
        window.Show();
        WindowLookTests.Pump(300);
        return window;
    }

    private static void Add(MainWindow window, params string[] names)
    {
        window.Add(names.Select(name => Path.Combine(Folder!, "in", name)));
        WindowLookTests.WaitFor(() => !window.IsBusy);
        WindowLookTests.Pump(300);
    }

    private void Convert(MainWindow window)
    {
        _ = window.ConvertForTest();
        for (int i = 0; window.IsBusy; i++)
        {
            WindowLookTests.Pump(150);
            if (window.IsBusy && i < 40)
                Shot($"working{i:00}");
        }

        WindowLookTests.Pump(200);
        foreach (var group in window.Groups)
            foreach (var file in group.Items.SelectMany(item => item.Job?.Files ?? []))
                File.Delete(file); // so the next film doesn't get a " (2)"
    }

    private static List<ComboBox> Lists(MainWindow window, int group) => [.. Find<ComboBox>(window.Groups[group].View)];

    private static FrameworkElement Button(MainWindow window, string name)
    {
        WindowLookTests.Pump(200); // it may have just been made
        return Find<ButtonBase>(window).First(button => System.Windows.Automation.AutomationProperties.GetName(button) == name || button.Content as string == name || Find<TextBlock>(button).Any(text => text.Text == name));
    }

    private static IEnumerable<T> Find<T>(DependencyObject within) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(within); i++)
        {
            var child = VisualTreeHelper.GetChild(within, i);
            if (child is T found)
                yield return found;
            foreach (var deeper in Find<T>(child))
                yield return deeper;
        }
    }

    /// <summary>A list that is open, with the mouse on its way to one of its choices.</summary>
    private void Open(string name, ComboBox list, int choice)
    {
        list.IsDropDownOpen = true;
        WindowLookTests.Pump(500);
        var popup = (Popup)list.Template.FindName("Popup", list) ?? Find<Popup>(list).First();
        var shown = (FrameworkElement)popup.Child;
        string file = $"{_film}-{name}-list.png";
        // With the room around it, which its shadow is in.
        var root = (FrameworkElement)PresentationSource.FromVisual(shown)!.RootVisual;
        WindowLookTests.Save(root, null, root.RenderSize, Path.Combine(Folder!, file), Scale);
        var at = _window.PointFromScreen(root.PointToScreen(default));
        var item = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(choice);
        var to = _window.PointFromScreen(item.PointToScreen(new Point(item.ActualWidth * 0.4, item.ActualHeight * 0.6)));
        Shot(name, null, new { file, at.X, at.Y }, to);
        list.IsDropDownOpen = false;
        WindowLookTests.Pump(300);
    }

    /// <param name="next">What gets clicked after this.</param>
    private void Shot(string name, FrameworkElement? next = null, object? list = null, Point? to = null)
    {
        WindowLookTests.Pump(name.StartsWith("working", StringComparison.Ordinal) ? 1 : 200);
        WindowLookTests.Save(_window, Path.Combine(Folder!, $"{_film}-{name}.png"), Scale);
        to ??= next is null ? null : _window.PointFromScreen(next.PointToScreen(new Point(next.ActualWidth * 0.55, next.ActualHeight * 0.6)));
        _shots.Add(new { name, list, to = to is { } point ? new { point.X, point.Y } : null });
    }

    private static Color Rgb(int color) => new() { A = 255, R = (byte)(color >> 16), G = (byte)(color >> 8), B = (byte)color };
}
