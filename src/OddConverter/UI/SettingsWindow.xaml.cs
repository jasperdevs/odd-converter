using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using Image = System.Windows.Controls.Image;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>The settings, laid out like OddSnap's.</summary>
public sealed partial class SettingsWindow : Window
{
    /// <summary>In a window narrower than this the menu opens over the page.</summary>
    private const double NarrowBelowWidth = 760;

    private static int _lastPage;
    private readonly StackPanel _update = new() { Orientation = System.Windows.Controls.Orientation.Horizontal };
    private bool? _narrow;
    private bool _menuOpen;
    private int _page = -1;

    public SettingsWindow()
    {
        InitializeComponent();
        SidebarLogo.Source = Parts.Logo;
        SidebarVersion.Text = "v" + OddSnap.App.Version;
        AutomationProperties.SetHeadingLevel(PageTitle, AutomationHeadingLevel.Level1);
        MenuPlace.Content = Parts.IconButton('\uE700', "Open menu", () => SetMenuOpen(true));
        _ = new OddSnap.UI.Controls.SlidingIndicator(NavIndicator, NavItems, System.Windows.Controls.Orientation.Vertical);
        Parts.Dress(this, Layout);
        ApplySidebarMode(narrow: false);
        SizeChanged += (_, _) => FitMenu();
        PreviewMouseDown += CloseResults;
#if WINDOWS
        // Otherwise the g of "setting" is cut off at the bottom.
        SearchBox.Padding = new Thickness(10, 4, 10, 4);
        SearchBox.VerticalContentAlignment = VerticalAlignment.Center;
#endif
        Deactivated += (_, _) => SearchPopup.IsOpen = false;
        Pages[Math.Min(_lastPage, Pages.Count - 1)].IsChecked = true;

        Updates.Changed += UpdateChanged;
        Theme.Changed += ShowLogo;
        Closed += (_, _) =>
        {
            Updates.Changed -= UpdateChanged;
            Theme.Changed -= ShowLogo;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape)
                return;
            e.Handled = true;
            if (_menuOpen)
                SetMenuOpen(false);
            else
                Close();
        };
    }

    /// <summary>The entries of the menu, in their order.</summary>
    internal IReadOnlyList<RadioButton> Pages => [GeneralTab, ConvertingTab, AboutTab];

    /// <summary>In English, in the same order.</summary>
    private static readonly string[] PageTitles = ["General", "Converting", "About"];

    private StackPanel MakePage(int page) => page switch { 0 => General(), 1 => Converting(), _ => About() };

    private void ShowLogo() => SidebarLogo.Source = Parts.Logo;

    private void UpdateChanged() => Dispatcher.BeginInvoke(ShowUpdate);

    private void TabChanged(object sender, RoutedEventArgs e)
    {
        int page = Pages.ToList().IndexOf((RadioButton)sender);
        if (page == _page)
            return;
        bool forward = page > _page;
        bool isFirst = _page < 0;
        _lastPage = _page = page;
        PageTitle.Text = Parts.T(PageTitles[page]);
        PagePlace.Content = MakePage(page);
        PageScroller.ScrollToTop();
        SetMenuOpen(false);
        if (!isFirst)
            PageTransition.EnterPage(PageScroller, forward);
    }

    private StackPanel General()
    {
        var now = Preferences.Current;
        var languages = LocalizationService.Languages.Where(language => LocalizationService.HasInterfaceTranslations(language.Code)).Select(language => (language.NativeName, language.Code, (string?)language.EnglishName)).Prepend((Parts.T("Auto (system language)"), LocalizationService.AutoLanguageCode, null));
        double[] scales = [0.8, 0.9, 1, 1.1, 1.2, 1.3, 1.4];
        return Page(
            WindowParts.Heading("Appearance", first: true),
            Parts.Setting('\uE8C1', "Language", null, Parts.Choice("Language", languages, now.Language, code => Later(() =>
            {
                Preferences.Change(to => to.Language = code);
                LocalizationService.ApplyCurrentCulture(code);
                if (FileMenu.IsOn)
                    FileMenu.TrySet(true); // the entry is in the language of the app
                OddSnap.App.OpenAgain();
            }), 200)),
            Parts.Setting('\uE8D2', "UI scale", "Makes text and controls in OddConverter larger or smaller.", Parts.Choice("UI scale", scales.Select(scale => ($"{scale * 100:0}%", scale, (string?)null)), now.UiScale, scale => Later(() =>
            {
                Preferences.Change(to => to.UiScale = scale);
                UiScale.Set(scale);
                OddSnap.App.OpenAgain();
            }), 120)),
            WindowParts.Heading("Right-click menu"),
            Parts.Setting('\uE962', "Show in the right-click menu", FileMenu.Note, Parts.TrySwitch(FileMenu.IsOn, FileMenu.TrySet)),
            WindowParts.Heading("Command line"),
            Parts.Setting('\uE756', "Use in the terminal", TerminalCommand.LineIsMissingIn is { } file ? Parts.T("Type oddconverter in any new terminal. This adds one line to {0}.", file) : "Type oddconverter in any new terminal.", Parts.TrySwitch(TerminalCommand.IsOn, TerminalCommand.TrySet)));
    }

    private StackPanel Converting()
    {
        var now = Preferences.Current;
        var page = Page(
            WindowParts.Heading("New files", first: true),
            Parts.Setting('\uE8AC', "Names", "{name} is the name of the original, {number} counts, and {date} is when it was taken, or else last changed.", NamePattern(now)),
            Parts.Setting('\uE73E', "Leave out what is there already", "Files that were converted before are not converted again.", Parts.Switch(now.SkipExisting, on => Preferences.Change(to => to.SkipExisting = on))),
            Parts.Setting('\uE72E', "Always remove the location", "Where a photo or video was taken is not in the new file.", Parts.Switch(now.RemoveLocation, on => Preferences.Change(to => to.RemoveLocation = on))),
            WindowParts.Heading("When it is done"),
            Parts.Setting('\uE838', "Open the folder", "Shows the new files as soon as all of them are there.", Parts.Switch(now.OpenFolderWhenDone, on => Preferences.Change(to => to.OpenFolderWhenDone = on))),
            Parts.Setting('\uE7F4', "Tell me", "A small message in the corner, when OddConverter isn't the window you are using.", Parts.Switch(now.ShowMessageWhenDone, on => Preferences.Change(to => to.ShowMessageWhenDone = on))),
            WindowParts.Heading("Speed"),
            Parts.Setting('\uE945', "Use the graphics card", "Converts long videos much faster. If it can't, the processor takes over.", Parts.Switch(now.UseGraphicsCard, on => Preferences.Change(to => to.UseGraphicsCard = on))));
        if (now.Presets.Count == 0)
            return page;
        var heading = WindowParts.Heading("Your presets");
        page.Children.Add(heading);
        foreach (var preset in now.Presets)
        {
            Border row = null!;
            row = Parts.Setting('\uE9E9', preset.Name!, About(preset), Parts.IconButton('\uE74D', "Delete", () =>
            {
                if (!ThemedConfirmDialog.Confirm(this, "Delete this preset?", preset.Name!, "Delete", "Cancel"))
                    return;
                Preferences.Change(to => to.Presets.RemoveAll(other => other.Name == preset.Name));
                page.Children.Remove(row);
                if (Preferences.Current.Presets.Count == 0)
                    page.Children.Remove(heading);
            }));
            page.Children.Add(row);
        }

        return page;
    }

    /// <summary>What a preset does, in a few words.</summary>
    private static string About(Choices preset)
    {
        string?[] words = [preset.Target!.Name, preset.Way == Preset.Fit.Name ? preset.Size : preset.Way is { } way ? Parts.T(way) : null, preset.Side is { } side ? side.EndsWith('%') ? side : side + " px" : null, preset.Quality is { } quality ? $"{Parts.T("Quality, 1 to 100")}: {quality}" : null, preset.Fps is { } fps ? $"{fps} FPS" : null, preset.Bitrate is { } bitrate ? $"{bitrate} kbit/s" : null];
        return string.Join(" · ", words.OfType<string>());
    }

    private static StackPanel NamePattern(Preferences now)
    {
        var example = Parts.Words("", Sizes.SmallText, quiet: true);
        example.Margin = new Thickness(0, 4, 0, 0);
        example.MaxWidth = 200;
        Parts.Announce(example);
        var box = new Wpf.Ui.Controls.TextBox { Text = now.NamePattern ?? "", PlaceholderText = "{name}", Width = 200, Height = Sizes.ControlHeight, Padding = new Thickness(10, 4, 10, 4), ClearButtonEnabled = false, MaxLength = 80, FontSize = Sizes.Text, VerticalContentAlignment = VerticalAlignment.Center };
        box.TextChanged += (_, _) =>
        {
            string pattern = box.Text.Trim();
            if (!Show(pattern))
                return;
            Preferences.Change(to => to.NamePattern = pattern.Length == 0 || pattern == "{name}" ? null : pattern);
        };
        Show(now.NamePattern ?? "");
        return new StackPanel { Width = 200, Children = { box, example } };

        // What comes out of it, or what is wrong with it.
        bool Show(string pattern)
        {
            var wrong = Engine.Names.Check(pattern);
            foreach (var part in (DependencyObject[])[box, example])
                if (wrong is null)
                    part.ClearValue(ForegroundProperty);
                else
                    ((FrameworkElement)part).SetResourceReference(ForegroundProperty, "SystemFillColorCriticalBrush");
            if (wrong is null)
                example.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            example.Text = wrong is null ? Engine.Names.Example(pattern) : Parts.T(wrong);
            return wrong is null;
        }
    }

    private StackPanel About()
    {
        var now = Preferences.Current;
        var page = Page(WindowParts.Heading("Updates", first: true));
        (_update.Parent as Grid)?.Children.Remove(_update); // it was on this page before
        page.Children.Add(Parts.Setting('\uE895', OddSnap.App.NameAndVersion, null, _update));
        ShowUpdate();
        if (Updates.CanUpdate)
        {
            page.Children.Add(Parts.Setting('\uE823', "Automatically check for updates", "Installs a new version when you close OddConverter.", Parts.Switch(now.CheckForUpdates, on => Preferences.Change(to => to.CheckForUpdates = on))));
            page.Children.Add(Parts.Setting('\uE789', "Show what's new after an update", null, Parts.Switch(now.ShowNewsAfterUpdate, on => Preferences.Change(to => to.ShowNewsAfterUpdate = on))));
        }

        page.Children.Add(WindowParts.Heading("Help"));
        page.Children.Add(Parts.Opens('\uE939', "Report a problem", "Opens a form on GitHub.", () => Opener.Page(Links.Report)));
        page.Children.Add(Parts.Opens('\uE8A5', "Logs", "What OddConverter wrote down when something went wrong.", () => { System.IO.Directory.CreateDirectory(Log.Folder); Opener.Show(Log.Folder); }));

        page.Children.Add(WindowParts.Heading("Links"));
        page.Children.Add(Parts.Opens('\uE943', "GitHub", "The source code. Report a bug here.", () => Opener.Page(Links.Code)));
        page.Children.Add(Parts.Opens('\uE8F2', "Discord", "Ask a question or talk to others.", () => Opener.Page(Links.Discord)));
        page.Children.Add(Parts.Opens('\uE774', "Website", null, () => Opener.Page(Links.Website)));
        page.Children.Add(Parts.Opens('\uE72E', "Privacy", "Nothing you convert leaves your computer.", () => Opener.Page(Links.Privacy)));
        page.Children.Add(Parts.Opens('\uE8F1', "Licenses", null, () => Opener.Page(Links.Notices)));

        page.Children.Add(WindowParts.Heading("Support"));
        page.Children.Add(Parts.Opens('\uEB51', "Donate", "OddConverter is free. A donation helps to keep it going.", () => Opener.Page(Links.Donate)));

        var logo = new Image { Source = Parts.Logo, Width = 48, Height = 48, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 32, 0, 8) };
        var line = Parts.Words(Parts.T("Free and open source file converter"), Sizes.SmallText, quiet: true);
        line.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        page.Children.Add(logo);
        page.Children.Add(line);
        return page;
    }

    private static StackPanel Page(params UIElement[] items)
    {
        var page = new StackPanel();
        foreach (var item in items)
            page.Children.Add(item);
        return page;
    }

    private void FitMenu()
    {
        bool narrow = ActualWidth < NarrowBelowWidth * UiScale.Current;
        if (_narrow != narrow)
            ApplySidebarMode(narrow);
    }

    private void ApplySidebarMode(bool narrow)
    {
        _narrow = narrow;
        Grid.SetColumnSpan(SidebarPane, narrow ? 2 : 1); // in a narrow window it takes no room of its own
        if (narrow)
            SidebarPane.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorQuarternaryBrush");
        else
            SidebarPane.Background = null;
        MenuPlace.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        PutSidebarOnGlass(narrow);
        SetMenuOpen(false);
    }

    /// <summary>On a Mac and in GNOME the menu goes up to the top of the window.</summary>
    partial void PutSidebarOnGlass(bool narrow);

    private void SetMenuOpen(bool open)
    {
        bool slide = open && !_menuOpen && !Motion.Disabled;
        _menuOpen = open;
        SidebarPane.Visibility = open || _narrow == false ? Visibility.Visible : Visibility.Collapsed;
        MenuDismissArea.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SidebarOffset.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, slide ? Motion.FromTo(-SidebarPane.Width, 0, 200, Motion.SmoothOut) : null);
        if (open)
            Pages[_page].Focus();
    }

    private void MenuDismissArea_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => SetMenuOpen(false);

    /// <summary>The list has to close first, before the window it is in goes away.</summary>
    private void Later(Action change) => Dispatcher.BeginInvoke(change, DispatcherPriority.Background);

    /// <summary>Ends OddConverter at once, so what is being converted comes first.</summary>
    private async Task RestartAsync()
    {
        foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToList())
            if (!await window.StopAsync(this))
                return;
        Updates.Restart();
    }

    private void ShowUpdate()
    {
        _update.Children.Clear();
        if (!Updates.CanUpdate)
        {
            _update.Children.Add(WindowParts.Answer("Website", () => Opener.Page(Links.Website)));
            return;
        }

        if (Updates.Status.Text.Length > 0)
        {
            var status = Parts.Words(Parts.T(Updates.Status), Sizes.SmallText, quiet: true);
            status.MaxWidth = 220;
            status.Margin = new Thickness(0, 0, 12, 0);
            _update.Children.Add(status);
        }

        Button button = Updates.Ready is null
            ? WindowParts.Answer("Check for updates", () => _ = Updates.CheckAsync())
            : WindowParts.Answer("Restart to update", () => _ = RestartAsync(), does: true);
        button.IsEnabled = !Updates.IsWorking;
        _update.Children.Add(button);
    }
}
