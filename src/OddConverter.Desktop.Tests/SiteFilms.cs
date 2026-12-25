using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OddConverter.Engine;
using OddConverter.Services;
using OddConverter.WindowTests;
using OddConverter.UI;
using OddSnap.Toolkit;
using SkiaSharp;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>
/// Pictures of the app at work on a Mac, for the website. scripts/site/films.py turns what this saves into films, and
/// .github/workflows/films.yml starts it. Everything in them is the real app that converts real files.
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
        AppThread.Run(All, TimeSpan.FromMinutes(20));
    }

    private void All()
    {
        AppThread.UseLook(mac: true, dark: true);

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
            Pump(200);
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
            Pump(300);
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
        Film("documents", () =>
        {
            var window = Main();
            Add(window, "Letter.docx", "Offer.docx", "Notes.md");
            Shot("files", Button(window, "Convert"));
            Convert(window);
            Shot("done");
        });
        Film("cut", () =>
        {
            var window = Main();
            Add(window, "Birthday party.mov");
            Shot("files", Button(window, "Preview and edit"));
            window.Close();
            var edit = Edit("Birthday party.mov", Formats.Mp4);
            var bar = Find<OddSnap.UI.TimelineBar>(edit).First();
            var start = Find<Wpf.Ui.Controls.TextBox>(edit).First();
            Point Handle(double at) => bar.TranslatePoint(new Point(7 + (bar.ActualWidth - 14) * at, 30), edit);
            Shot("opened", to: Handle(0));
            for (int i = 1; i <= 12; i++)
            {
                start.Text = $"0:{i * 0.4:00.0}";
                Pump(60);
                AppThread.WaitFor(() => edit.IsReadyForTest);
                Shot($"drag{i:00}", to: Handle(i * 0.4 / 16));
            }

            Shot("cut", Button(edit, "Done"));
        });
        Film("compare", () =>
        {
            var window = Main();
            Add(window, "IMG_2041.heic", "IMG_2042.heic");
            Shot("files", Button(window, "Preview and edit"));
            window.Close();
            var edit = Edit("IMG_2041.heic", Formats.Jpg);
            Shot("opened", Button(edit, "Compare"));
            edit.CompareForTest();
            AppThread.WaitFor(() => edit.IsReadyForTest);
            var view = edit.ViewForTest;
            Point At(double across) => view.TranslatePoint(new Point(view.ActualWidth * across, view.ActualHeight * 0.6), edit);
            Shot("compared", to: At(0.5));
            for (int i = 0; i < 36; i++)
            {
                double across = 0.5 + 0.24 * Math.Sin(i / 35.0 * 2 * Math.PI);
                view.DivideForTest(across);
                Shot($"drag{i:00}", to: At(across));
            }
        });
        Film("three", () => // for scripts/site/pictures.py
        {
            _window = Scenes.Open("Three", AppThread.WaitFor);
            Shot("files");
        });
        Film("location", () =>
        {
            var settings = new SettingsWindow { Width = 780, Height = 500 };
            _window = settings;
            settings.Show();
            settings.Pages[1].IsChecked = true;
            Pump(400);
            var toggle = Find<ToggleButton>(_window).OfType<Wpf.Ui.Controls.ToggleSwitch>().ElementAt(0);
            Shot("off", toggle);
            toggle.IsChecked = true;
            Shot("on");
            toggle.IsChecked = false;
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
        Pump(50);
        File.WriteAllText(Path.Combine(Folder!, name + ".json"), JsonSerializer.Serialize(_shots));
    }

    private MainWindow Main()
    {
        // As small as it gets, so its words can be read in a picture on a phone.
        var window = new MainWindow { Width = _film == "hero" ? 640 : 600, Height = _film == "hero" ? 500 : 420 };
        _window = window;
        window.Show();
        Pump(300);
        return window;
    }

    private EditWindow Edit(string name, Format target)
    {
        var source = Source.Open(Path.Combine(Folder!, "in", name));
        var edit = new EditWindow(new FileItem(source), Formats.TargetsOf(source), target, _ => new Options()) { Width = 700, Height = 540 + 32 };
        // The bar with the name comes from the system, and is not in a picture that is made in memory.
        var inside = (UIElement)edit.Content;
        edit.Content = null;
        var title = new TextBlock { Text = name, Height = 32, Padding = new Thickness(0, 7, 0, 0), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        DockPanel.SetDock(title, Dock.Top);
        edit.Content = new DockPanel { Children = { title, inside } };
        _window = edit;
        edit.Show();
        AppThread.WaitFor(() => edit.IsReadyForTest);
        return edit;
    }

    private static void Add(MainWindow window, params string[] names)
    {
        window.Add(names.Select(name => Path.Combine(Folder!, "in", name)));
        AppThread.WaitFor(() => !window.IsBusy);
        Pump(300);
    }

    private void Convert(MainWindow window)
    {
        _ = window.ConvertForTest();
        for (int i = 0; window.IsBusy; i++)
        {
            Pump(150);
            if (window.IsBusy && i < 40)
                Shot($"working{i:00}");
        }

        Pump(200);
        foreach (var group in window.Groups)
            foreach (var file in group.Items.SelectMany(item => item.Job?.Files ?? []))
                File.Delete(file); // so the next film doesn't get a " (2)"
    }

    private static List<ComboBox> Lists(MainWindow window, int group) => [.. Find<ComboBox>(window.Groups[group].View)];

    private static FrameworkElement Button(Window window, string name)
    {
        Pump(200); // it may have just been made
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

    private static void Pump(int milliseconds)
    {
        for (var until = DateTime.UtcNow.AddMilliseconds(milliseconds); ;)
        {
            AppThread.Settle();
            if (DateTime.UtcNow >= until)
                return;
            AppThread.Breathe(5);
        }
    }

    /// <summary>A list that is open, with the mouse on its way to one of its choices.</summary>
    private void Open(string name, ComboBox list, int choice)
    {
        list.IsDropDownOpen = true;
        Pump(500);
        var shown = (FrameworkElement)Find<Popup>(list).First().Child!;
        var item = (ComboBoxItem)list.Items[choice]!;
        // As if the mouse were there already.
        foreach (var other in list.Items.OfType<ComboBoxItem>())
            other.IsHighlighted = other == item;
        Pump(50);
        string file = $"{_film}-{name}-list.png";
        var surface = shown.Surface!;
        var glass = Save(surface, file);
        var at = _window.PointFromScreen(surface.Root.PointToScreen(default));
        var to = _window.PointFromScreen(item.PointToScreen(new Point(item.ActualWidth * 0.4, item.ActualHeight * 0.6)));
        Shot(name, null, new { file, at.X, at.Y, glass }, to);
        list.IsDropDownOpen = false;
        Pump(300);
    }

    /// <param name="next">What gets clicked after this.</param>
    private void Shot(string name, FrameworkElement? next = null, object? list = null, Point? to = null)
    {
        Pump(name.StartsWith("working", StringComparison.Ordinal) || name.StartsWith("drag", StringComparison.Ordinal) ? 1 : 200);
        var glass = Save(_window.Surface!, $"{_film}-{name}.png");
        to ??= next is null ? null : _window.PointFromScreen(next.PointToScreen(new Point(next.ActualWidth * 0.55, next.ActualHeight * 0.6)));
        _shots.Add(new { name, glass, list, to = to is { } point ? new { point.X, point.Y } : null });
    }

    /// <returns>Where the picture has a hole for the glass of the system.</returns>
    private static List<object> Save(Surface surface, string file)
    {
        using var picture = AppThread.Draw(surface, Scale, out var glass);
        using var stream = File.Create(Path.Combine(Folder!, file));
        picture.Encode(stream, SKEncodedImageFormat.Png, 60);
        return [.. glass.Select(area => (object)new { area.Bounds.X, area.Bounds.Y, area.Bounds.Width, area.Bounds.Height, area.Radius })];
    }
}
