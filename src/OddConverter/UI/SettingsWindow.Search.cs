using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OddSnap.Services;
using OddSnap.UI;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>Finds every setting on every page, as OddSnap's search does, and goes there.</summary>
public sealed partial class SettingsWindow
{
    /// <summary>One thing that can be found. Its texts are in English, and it is found in the language of the app too.</summary>
    private sealed record Entry(int Page, string PageTitle, string Section, string Title, string About)
    {
        public int Score(string typed) => Math.Max(SettingsSearchMatcher.Score(typed, Both(Title), [.. Both(About), .. Both(Section), .. Both(PageTitle)]),
            typed.Length > 2 && OtherWords.TryGetValue(Title, out var others) && others.Any(word => word.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) ? 65 : 0);

        private static string[] Both(string text) => text.Length == 0 ? [] : [text, Parts.T(text)];
    }

    /// <summary>What people type for settings that have another name.</summary>
    private static readonly Dictionary<string, string[]> OtherWords = new()
    {
        ["Use the graphics card"] = ["GPU", "hardware", "acceleration", "NVIDIA", "AMD", "Intel", "NVENC", "fast"],
        ["Always remove the location"] = ["GPS", "privacy", "place", "metadata", "EXIF"],
        ["Names"] = ["rename", "filename", "pattern"],
        ["Leave out what is there already"] = ["overwrite", "replace", "skip", "duplicate"],
        ["Show in the right-click menu"] = ["context menu", "menu", "Explorer", "Finder"],
        ["Use in the terminal"] = ["command", "CLI", "PowerShell", "PATH"],
        ["Language"] = ["Deutsch", "Español", "Français", "Italiano", "Português", "Polski", "Nederlands", "Türkçe", "Русский", "Українська", "العربية", "中文", "日本語", "한국어", "translation"],
        ["UI scale"] = ["font size", "text size", "zoom", "bigger", "larger", "magnify"],
        [OddSnap.App.NameAndVersion] = ["check for updates", "version", "new version", "upgrade"],
        ["Tell me"] = ["notification", "alert"],
    };

    /// <summary>What is not a setting, because it is different every time.</summary>
    private static readonly string[] BesideFiles = ["quality", "format", "resolution", "bitrate", "codec", "volume", "compress", "size", "PDF", "sound", "video", "picture", "subtitle", "trim", "cut", "crop", "rotate", "turn", "join", "merge", "pages"];
    private static readonly string[] BesideConvert = ["save", "output", "destination", "folder", "where", "same folder"];
    private static readonly string[] Colors = ["dark", "light", "theme", "mode", "color", "colour"];

    private List<Entry>? _entries;
    private DispatcherTimer? _marked;

    private List<Entry> Entries()
    {
        var all = new List<Entry>();
        for (int page = 0; page < Pages.Count; page++)
        {
            string section = "";
            all.Add(new(page, PageTitles[page], "", PageTitles[page], ""));
            foreach (FrameworkElement part in (page == _page ? (StackPanel)PagePlace.Content : MakePage(page)).Children)
            {
                if (part is TextBlock heading && part.Tag is null)
                    section = LocalizationService.ToSourceKey(heading.Text);
                else if (part.Tag is (string title, string about))
                    all.Add(new(page, PageTitles[page], section, title, about));
            }
        }

        return all;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string typed = SearchBox.Text.Trim();
        SearchResults.Items.Clear();
        if (typed.Length < 2)
        {
            SearchPopup.IsOpen = false;
            return;
        }

        _entries ??= Entries();
        foreach (var entry in _entries.Select(entry => (Entry: entry, Score: entry.Score(typed))).Where(found => found.Score > 0).OrderByDescending(found => found.Score).Select(found => found.Entry).Take(8))
            SearchResults.Items.Add(Result(entry));
        if (SearchResults.Items.Count == 0)
        {
            var none = Parts.Words(Parts.T(IsOneOf(Colors) ? "OddConverter is as light or dark as your system." : IsOneOf(BesideConvert) ? "You choose this beside \"Convert\"." : IsOneOf(BesideFiles) ? "You choose this beside your files." : "No matching settings"), Sizes.SmallText, quiet: true);
            bool IsOneOf(string[] words) => typed.Length > 2 && Array.Exists(words, word => word.StartsWith(typed, StringComparison.OrdinalIgnoreCase) || $" {typed}".Contains(" " + word, StringComparison.OrdinalIgnoreCase));
            Parts.Announce(none);
            SearchResults.Items.Add(new ListBoxItem { Content = none, IsEnabled = false });
        }

        SearchPopup.IsOpen = true;
    }

    private static ListBoxItem Result(Entry entry)
    {
        var title = Parts.Words(Parts.T(entry.Title), wraps: false);
        var place = Parts.Words(entry.Section.Length == 0 ? Parts.T(entry.PageTitle) : $"{Parts.T(entry.PageTitle)} > {Parts.T(entry.Section)}", Sizes.SmallText, quiet: true, wraps: false);
        place.Margin = new Thickness(0, 1, 0, 0);
        var item = new ListBoxItem { Tag = entry, Content = new StackPanel { Children = { title, place } } };
        AutomationProperties.SetName(item, $"{title.Text}, {place.Text}");
        return item;
    }

    private void SearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0:
                SearchBox.Text = "";
                e.Handled = true;
                break;
            case Key.Down when SearchPopup.IsOpen && SearchResults.Items[0] is ListBoxItem { IsEnabled: true } first:
                SearchResults.SelectedIndex = 0;
                first.Focus();
                e.Handled = true;
                break;
            case Key.Enter when SearchPopup.IsOpen:
                if (SearchResults.Items[0] is ListBoxItem { Tag: Entry best })
                    GoTo(best);
                e.Handled = true;
                break;
        }
    }

    private void SearchResults_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject from && ItemsControl.ContainerFromElement(SearchResults, from) is ListBoxItem { Tag: Entry entry })
            GoTo(entry);
    }

    private void SearchResults_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SearchResults.SelectedItem is ListBoxItem { Tag: Entry entry })
        {
            e.Handled = true;
            GoTo(entry);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            SearchPopup.IsOpen = false;
            SearchBox.Focus();
        }
    }

    /// <summary>A click anywhere else closes the results.</summary>
    private void CloseResults(object sender, MouseButtonEventArgs e)
    {
        if (SearchPopup.IsOpen && !SearchBox.IsMouseOver && !SearchPanel.IsMouseOver)
            SearchPopup.IsOpen = false;
    }

    private void GoTo(Entry entry)
    {
        SearchPopup.IsOpen = false;
        SearchBox.Text = "";
        Pages[entry.Page].IsChecked = true;
        SetMenuOpen(false);
        var row = ((StackPanel)PagePlace.Content).Children.Cast<FrameworkElement>().FirstOrDefault(part => part.Tag is (string title, string) && title == entry.Title);
        // The page has to be laid out before it can be scrolled.
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            if (row is null)
            {
                Pages[entry.Page].Focus();
                return;
            }

            row.BringIntoView();
            if (row is Border card)
                Mark(card);
            row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
    }

    /// <summary>Shows for a moment which one it is.</summary>
    private void Mark(Border card)
    {
        _marked?.Stop();
        var edge = card.BorderThickness;
        card.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        if (edge == default)
            card.BorderThickness = new Thickness(1);
        _marked = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        _marked.Tick += (timer, _) =>
        {
            ((DispatcherTimer)timer!).Stop();
            if (edge == default)
                card.BorderThickness = edge;
            card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        };
        _marked.Start();
    }

    internal void SearchForTest(string text) => SearchBox.Text = text;

    internal IReadOnlyList<string> FoundForTest => [.. SearchResults.Items.Cast<ListBoxItem>().Select(item => item.Tag is Entry entry ? entry.Title : "")];

    internal void GoToFirstForTest() => GoTo((Entry)((ListBoxItem)SearchResults.Items[0]).Tag);
}
