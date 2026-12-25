using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>All settings, on one page. There are few enough of them.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly ScrollViewer _layout = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly StackPanel _update = new() { Orientation = System.Windows.Controls.Orientation.Horizontal };

    public SettingsWindow()
    {
        Title = Parts.T("OddConverter Settings");
        Width = 640;
        Height = 600;
        MinWidth = 480;
        MinHeight = 360;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = _layout;
        Build();
        Parts.Dress(this, _layout);
        Updates.Changed += UpdateChanged;
        Closed += (_, _) => Updates.Changed -= UpdateChanged;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape)
                return;
            e.Handled = true;
            Close();
        };
    }

    private void UpdateChanged() => Dispatcher.BeginInvoke(ShowUpdate);

    private void Build()
    {
        var now = Preferences.Current;
        var languages = LocalizationService.Languages.Where(language => LocalizationService.HasInterfaceTranslations(language.Code)).Select(language => (language.NativeName, language.Code, (string?)language.EnglishName)).Prepend((Parts.T("Auto (system language)"), LocalizationService.AutoLanguageCode, null));
        var page = new StackPanel { Margin = new Thickness(Sizes.WindowEdge, 12, Sizes.WindowEdge, Sizes.WindowEdge) };
        _layout.Content = page;

        page.Children.Add(WindowParts.Heading("Converting", first: true));
        page.Children.Add(Parts.Setting('\uE838', "Open the folder when it is done", null, Parts.Switch(now.OpenFolderWhenDone, on => Preferences.Change(to => to.OpenFolderWhenDone = on))));
        page.Children.Add(Parts.Setting('\uE72E', "Always remove the location", "Where a photo or video was taken is not in the new file.", Parts.Switch(now.RemoveLocation, on => Preferences.Change(to => to.RemoveLocation = on))));
        page.Children.Add(Parts.Setting('\uE945', "Use the graphics card", "Converts long videos much faster. If it fails, the processor takes over.", Parts.Switch(now.UseGraphicsCard, on => Preferences.Change(to => to.UseGraphicsCard = on))));
        page.Children.Add(Parts.Setting('\uE962', "Convert with the right-click menu", FileMenu.Note, Parts.Switch(FileMenu.IsOn, on =>
        {
            FileMenu.TrySet(on);
            Preferences.Change(to => to.AskedAboutFileMenu = true);
        })));

        page.Children.Add(WindowParts.Heading("Appearance"));
        page.Children.Add(Parts.Setting('\uE8C1', "Language", null, Parts.Choice("Language", languages, now.Language, code => Later(() =>
        {
            Preferences.Change(to => to.Language = code);
            LocalizationService.ApplyCurrentCulture(code);
            OddSnap.App.OpenAgain();
        }), 200)));
        double[] scales = [0.8, 0.9, 1, 1.1, 1.2, 1.3, 1.4];
        page.Children.Add(Parts.Setting('\uE8D2', "UI scale", null, Parts.Choice("UI scale", scales.Select(scale => ($"{scale * 100:0}%", scale, (string?)null)), now.UiScale, scale => Later(() =>
        {
            Preferences.Change(to => to.UiScale = scale);
            UiScale.Set(scale);
            OddSnap.App.OpenAgain();
        }), 120)));

        page.Children.Add(WindowParts.Heading("Updates"));
        if (Updates.CanUpdate)
        {
            page.Children.Add(Parts.Setting('\uE895', "Automatically check for updates", null, Parts.Switch(now.CheckForUpdates, on => Preferences.Change(to => to.CheckForUpdates = on))));
            page.Children.Add(Parts.Setting('\uE789', "Show what's new after an update", null, Parts.Switch(now.ShowNewsAfterUpdate, on => Preferences.Change(to => to.ShowNewsAfterUpdate = on))));
        }

        page.Children.Add(Parts.Setting('\uE946', OddSnap.App.NameAndVersion, null, _update));
        ShowUpdate();

        page.Children.Add(WindowParts.Heading("About"));
        var about = Parts.Words(Parts.T("Free and open source. Nothing you convert leaves your computer."), quiet: true);
        var links = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (name, open) in ((string, Action)[])
        [
            ("Website", () => Opener.Page(Links.Website)), ("Source code", () => Opener.Page(Links.Code)), ("Report a problem", () => Opener.Page(Links.Report)),
            ("Donate", () => Opener.Page(Links.Donate)), ("Privacy", () => Opener.Page(Links.Privacy)), ("Licenses", () => Opener.Page(Links.Notices)), ("Logs", () => { System.IO.Directory.CreateDirectory(Log.Folder); Opener.Show(Log.Folder); }),
        ])
        {
            var link = new Hyperlink(new Run(Parts.T(name)));
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
            link.Click += (_, _) => open();
            links.Children.Add(new TextBlock(link) { FontSize = Sizes.Text, Margin = new Thickness(0, 0, 20, 4) });
        }

        page.Children.Add(Parts.Card(new StackPanel { Children = { about, links } }, new Thickness(16, 12, 16, 10)));
    }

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
