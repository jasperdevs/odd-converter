using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Wpf.Ui.Controls;
using Image = System.Windows.Controls.Image;

namespace OddConverter.UI;

/// <summary>
/// The first start, which is the same window in every app of the family: what the app is for, and the one thing that it
/// can't find out by itself. The main window opens when this one is closed.
/// </summary>
internal sealed class StartWindow : Window
{
    private const double Side = 32;
    private readonly System.Windows.Controls.TextBlock _problem = Parts.Words("", Sizes.SmallText, quiet: true);

    public StartWindow()
    {
        Title = "OddConverter"; // for the taskbar. The window itself doesn't show it
        Width = 520;
        Height = 560;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var logo = new Image { Source = Parts.Tile, Width = 56, Height = 56, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var title = Parts.Words(Parts.T("Welcome to OddConverter"), Sizes.Title);
        title.FontWeight = FontWeights.SemiBold;
        title.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "UiDisplayFontFamily");
        title.Margin = new Thickness(0, 12, 0, 0);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var about = Parts.Words(Parts.T("Drop your files, choose what they become, and press Convert. Nothing is uploaded."), quiet: true);
        about.Margin = new Thickness(0, 4, 0, 20);
        FileMenuSwitch = Parts.Switch(true, _ => _problem.Text = "");
        var asked = Parts.Setting(null, "Show in the right-click menu", FileMenu.Note, FileMenuSwitch);

        var start = WindowParts.Answer("Get started", Begin, does: true);
        start.IsDefault = true;
        DockPanel.SetDock(start, Dock.Right);
        var bottom = new DockPanel { Margin = new Thickness(Side, 20, Side, 24), Children = { start, _problem } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        Parts.Announce(_problem);
        // What doesn't fit scrolls, and the button stays where it is.
        var layout = new DockPanel
        {
            Children =
            {
                bottom,
                new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = new StackPanel { Margin = new Thickness(Side, 0, Side, 0), Children = { logo, title, about, asked } } },
            },
        };
        Content = layout;
        Parts.Dress(this, layout);
        Parts.HideTitle(this, layout);
        Loaded += (_, _) => start.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape)
                return;
            e.Handled = true;
            Close();
        };
    }

    internal ToggleSwitch FileMenuSwitch { get; }

    /// <summary>A file came in between, and that comes first. This window opens again the next time.</summary>
    public bool IsPostponed { get; private set; }

    public void Postpone()
    {
        IsPostponed = true;
        Close();
    }

    /// <summary>Does what is chosen. Closing the window instead changes nothing in the system.</summary>
    internal void Begin()
    {
        if (FileMenuSwitch.IsChecked == true && !FileMenu.TrySet(true))
        {
            FileMenuSwitch.IsChecked = false;
            _problem.Text = Parts.T("It did not work");
            return;
        }

        Close();
    }
}
