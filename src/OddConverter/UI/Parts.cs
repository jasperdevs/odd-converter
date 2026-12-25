using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OddConverter.Engine;
using OddSnap.Helpers;
using OddSnap.Services;
using OddSnap.UI;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Message = OddConverter.Engine.Message;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>What OddConverter's windows are put together from, besides OddSnap's <see cref="WindowParts"/>.</summary>
internal static class Parts
{
    /// <summary>For title bars and the taskbar. The system picks the size it needs.</summary>
    public static BitmapFrame Icon { get; } = Load("oddconverter.ico");

    /// <summary>The logo without its tile, for showing it inside a window: light on dark, and dark on light.</summary>
    public static ImageSource Logo => Theme.IsDark ? OnDark.Value : OnLight.Value;

    /// <summary>The logo on its tile, in the color of the app. Only the first start shows it.</summary>
    public static ImageSource Tile { get; } = Load("oddconverter_tile.png");

    private static readonly Lazy<BitmapFrame> OnDark = new(() => Load("oddconverter_on_dark.png")), OnLight = new(() => Load("oddconverter_on_light.png"));

    private static BitmapFrame Load(string name) => BitmapFrame.Create(new Uri("pack://application:,,,/Assets/" + name), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    public static string T(string text) => LocalizationService.Translate(text);

    /// <summary>A text of the engine in the language of the app, with its values filled in.</summary>
    public static string T(Message message) => message.Values.Length == 0 ? T(message.Text) : T(message.Text, message.Values);

    public static string T(string text, params object[] values) =>
        LocalizationService.Format(text, LocalizationService.ReadsFromTheRight ? [.. values.Select(value => value is string name ? LocalizationService.AsCode(name) : value)] : values);

    /// <summary>For names of files and sizes, which Arabic and Hebrew would turn round. They still begin at the right there.</summary>
    public static void KeepOrder(TextBlock text)
    {
        LocalizationService.SetIsLeftToRight(text, true);
        if (!LocalizationService.ReadsFromTheRight)
            return;
        text.FlowDirection = System.Windows.FlowDirection.LeftToRight;
        text.TextAlignment = TextAlignment.Right;
    }

    /// <summary>An icon of the system. See ICONS in OddSnap's build-icons.py for those that Linux and macOS have too.</summary>
    public static TextBlock Glyph(char icon, double size = Sizes.Icon, string brush = "TextFillColorPrimaryBrush")
    {
        var glyph = new TextBlock { Text = icon.ToString(), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return glyph;
    }

    public static TextBlock Words(string text, double size = Sizes.Text, bool quiet = false, bool wraps = true)
    {
        var words = new TextBlock { Text = text, FontSize = size, TextWrapping = wraps ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wraps ? TextTrimming.None : TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        words.SetResourceReference(TextBlock.ForegroundProperty, quiet ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        return words;
    }

    /// <summary>A screen reader says this text once it is shown.</summary>
    public static void Announce(TextBlock text)
    {
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
#if WINDOWS
        text.Loaded += (_, _) => System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
#endif
    }

    /// <summary>A button with an icon, and its name in the tip or beside it.</summary>
    public static Button IconButton(char icon, string name, Action clicked, bool showText = false, bool quiet = true)
    {
        string translated = T(name);
        var button = new Button
        {
            Height = Sizes.ControlHeight,
            Padding = showText ? new Thickness(12, 0, 12, 0) : new Thickness(0),
            FontSize = Sizes.Text,
            ToolTip = showText ? null : translated,
            Appearance = quiet ? ControlAppearance.Transparent : ControlAppearance.Secondary,
            Content = showText ? WindowParts.Row(8, Glyph(icon), Words(translated, wraps: false)) : Glyph(icon),
        };
        if (!showText)
            button.Width = Look.IconButtonWidth;
        if (quiet)
            button.BorderThickness = default;
        AutomationProperties.SetName(button, translated);
        button.Click += (_, _) => clicked();
        return button;
    }

    /// <summary>The box around things that belong together, as in the settings of the system.</summary>
    public static Border Card(UIElement content, Thickness? padding = null)
    {
        var card = new Border { Child = content, Padding = padding ?? new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 0, 4), BorderThickness = Look.Outline, SnapsToDevicePixels = true };
        card.SetResourceReference(Border.CornerRadiusProperty, "ControlCornerRadius");
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }

    /// <summary>A list to choose one from.</summary>
    public static System.Windows.Controls.ComboBox Choice<TValue>(string name, IEnumerable<(string Text, TValue Value, string? Tip)> items, TValue selected, Action<TValue> chosen, double width = 160)
    {
        var box = new System.Windows.Controls.ComboBox { MinWidth = width, FontSize = Sizes.Text, VerticalAlignment = VerticalAlignment.Center };
        // Someone who chose something and then turns the wheel wants to see more files, not to choose something else.
        box.PreviewMouseWheel += (_, e) =>
        {
            if (box.IsDropDownOpen || VisualTreeHelper.GetParent(box) is not UIElement around)
                return;
            e.Handled = true;
            around.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        foreach (var (text, value, tip) in items)
        {
            var item = new ComboBoxItem { Content = text, Tag = value, ToolTip = tip };
            LocalizationService.SetSkipContentLocalization(item, true);
            box.Items.Add(item);
            if (EqualityComparer<TValue>.Default.Equals(value, selected))
                box.SelectedItem = item;
        }

        AutomationProperties.SetName(box, T(name));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: var tag })
                chosen((TValue)tag!);
        };
        return box;
    }

    /// <summary>One setting: an icon, what it is, and what changes it. On Linux and macOS those below each other become one box.</summary>
    /// <param name="icon">None in the first start.</param>
    public static Border Setting(char? icon, string title, string? about, FrameworkElement control)
    {
        AutomationProperties.SetName(control, T(title));
        control.VerticalAlignment = VerticalAlignment.Center;
        var row = About(icon, title, about);
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(control, 2);
        row.Children.Add(control);
        var card = Card(row);
        card.Tag = (title, about ?? ""); // for the search
        OfSystem(card, "SettingCard");
        return card;
    }

    /// <summary>A row that opens something: all of it is the button, with an arrow at its end.</summary>
    public static CardAction Opens(char icon, string title, string? about, Action clicked)
    {
        var action = new CardAction { Content = About(icon, title, about), Padding = new Thickness(16, 8, 16, 8), MinHeight = 68, Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        action.Tag = (title, about ?? "");
        OfSystem(action, "SupportCardAction");
        AutomationProperties.SetName(action, T(title));
        action.Click += (_, _) => clicked();
        return action;
    }

    /// <summary>The look that Linux or macOS has for something. Windows has none of these, and there it stays as it is.</summary>
    private static void OfSystem(FrameworkElement element, string style)
    {
        if (Application.Current.TryFindResource(style) is not Style own)
            return;
        element.ClearValue(FrameworkElement.MarginProperty);
        element.ClearValue(FrameworkElement.MinHeightProperty);
        if (element is Border border)
        {
            border.ClearValue(Border.PaddingProperty);
            border.ClearValue(Border.BorderThicknessProperty);
            border.ClearValue(Border.CornerRadiusProperty);
        }
        else if (element is System.Windows.Controls.Control control)
        {
            control.ClearValue(System.Windows.Controls.Control.PaddingProperty);
        }

        element.Style = own;
    }

    /// <summary>The left side of a setting.</summary>
    private static Grid About(char? icon, string title, string? about)
    {
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Children = { Words(T(title)) } };
        if (about is not null)
        {
            var line = Words(T(about), Sizes.SmallText, quiet: true);
            line.Margin = new Thickness(0, 2, 0, 0);
            texts.Children.Add(line);
        }

        var row = new Grid { MinHeight = 52 };
        OfSystem(row, "SettingRow");
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        if (icon is not { } sign)
            return row;
        var frame = new Border { Width = 24, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center, Child = Glyph(sign, Sizes.PictureIcon) };
        OfSystem(frame, "SettingIconFrame");
        row.Children.Insert(0, frame);
        return row;
    }

    public static ToggleSwitch Switch(bool on, Action<bool> changed)
    {
        var toggle = new ToggleSwitch { IsChecked = on, OnContent = T("On"), OffContent = T("Off") };
#if WINDOWS
        toggle.LabelPosition = ElementPlacement.Left;
#else
        toggle.LabelPosition = "Left";
#endif
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    /// <summary>A switch for something that can fail. Then it goes back, and says so.</summary>
    public static ToggleSwitch TrySwitch(bool on, Func<bool, bool> tryChange)
    {
        ToggleSwitch toggle = null!;
        bool goesBack = false;
        return toggle = Switch(on, now =>
        {
            if (goesBack)
                return;
            bool worked = tryChange(now);
            (toggle.OnContent, toggle.OffContent) = worked ? (T("On"), T("Off")) : (T("It did not work"), T("It did not work"));
            if (worked)
                return;
            goesBack = true;
            toggle.IsChecked = !now;
            goesBack = false;
        });
    }

    /// <summary>
    /// Makes the controls in a panel anew. Then the one in the same place has the focus again, or someone who uses the
    /// keyboard would have to start over after each choice.
    /// </summary>
    public static void KeepFocus(System.Windows.Controls.Panel panel, Action makeAgain)
    {
        int place = -1;
        for (int i = 0; i < panel.Children.Count; i++)
            if (panel.Children[i].IsKeyboardFocusWithin)
                place = i;
        makeAgain();
        if (place >= 0)
            FocusSoon(() => panel.Children.Count == 0 ? null : panel.Children[Math.Min(place, panel.Children.Count - 1)], panel);
    }

    /// <summary>Once it is on the screen.</summary>
    public static void FocusSoon(Func<UIElement?> find, DependencyObject near) => near.Dispatcher.BeginInvoke(() =>
    {
        if (find() is FrameworkElement element && !(element.Focusable && element.Focus()))
            element.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
    }, System.Windows.Threading.DispatcherPriority.Background);

    /// <summary>A small panel in the corner. Windows makes one out of any window. On a Mac it is on glass, as its messages are.</summary>
    public static void Float(Window window, Border content)
    {
#if !WINDOWS
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = System.Windows.Media.Brushes.Transparent;
        content.CornerRadius = new CornerRadius(Look.SurfaceRadius);
        content.SetResourceReference(Border.BackgroundProperty, Look.PanelBrush);
#endif
    }

    /// <summary>For the first start: no name in the bar at the top, and what is in the window begins beside its button.</summary>
    public static void HideTitle(Window window, FrameworkElement layout)
    {
#if WINDOWS
        layout.Margin = new Thickness(0, 28 - OddSnapWindowChrome.TitleBarHeight, 0, 0);
        window.Loaded += (_, _) =>
        {
            if (window.Template.FindName("TitleText", window) is UIElement title)
                title.Visibility = Visibility.Hidden;
        };
#else
        TitleBar.Extend(window, SystemLook.IsMac ? 32 : 46);
        layout.Margin = new Thickness(0, SystemLook.IsMac ? 44 : 52, 0, 0);
#endif
    }

    /// <summary>What every window has: the font, the colors, and the title bar of the family.</summary>
    public static void Dress(Window window, FrameworkElement layout)
    {
        window.FontFamily = UiChrome.UiFontFamily;
        window.Icon = Icon;
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        window.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextFillColorPrimaryBrush");
        LocalizationService.ApplyTo(window);
        WindowReveal.ShowWhenDrawn(window);
        UiScale.ApplyToWindow(window, layout, scaleWindowBounds: true);
        OddSnapWindowChrome.BlendTitleBar(window);
    }
}
