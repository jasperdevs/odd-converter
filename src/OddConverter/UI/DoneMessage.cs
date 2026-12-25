using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OddSnap.Helpers;
using OddSnap.Services;
using OddSnap.UI;

namespace OddConverter.UI;

/// <summary>A small message in the corner for someone who does something else meanwhile. It never takes the keyboard.</summary>
internal sealed class DoneMessage : Window
{
    private static readonly TimeSpan Stays = TimeSpan.FromSeconds(10);
    private static DoneMessage? _current;

    private DoneMessage(string text, Action show)
    {
        Title = "OddConverter";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = UiChrome.UiFontFamily;
        OddSnapWindowChrome.Apply(this);
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var words = Parts.Words(text);
        Parts.Announce(words);
        var close = Parts.IconButton('\uE711', "Close", Close);
        close.VerticalAlignment = VerticalAlignment.Top;
        var open = WindowParts.Answer("Show in folder", () => { show(); Close(); });
        open.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(open, Dock.Bottom);
        var content = new Border { Padding = new Thickness(16, 12, 12, 16), Child = new DockPanel { Children = { open, close, words } } };
        Content = content;
        Parts.Float(this, content);
        LocalizationService.ApplyTo(this);
        UiScale.ApplyToWindow(this, content, scaleWindowBounds: true);
        SizeChanged += (_, _) => PutInCorner();
        Loaded += (_, _) => PutInCorner();

        var leave = new DispatcherTimer { Interval = Stays };
        leave.Tick += (_, _) => Close();
        MouseEnter += (_, _) => leave.Stop();
        MouseLeave += (_, _) => leave.Start();
        Closed += (_, _) =>
        {
            leave.Stop();
            if (_current == this)
                _current = null;
        };
        leave.Start();
    }

    /// <summary>One at a time: a new one takes the place of the old one.</summary>
    public static DoneMessage Show(string text, Action show)
    {
        _current?.Close();
        _current = new DoneMessage(text, show);
        _current.Show();
        return _current;
    }

    private void PutInCorner()
    {
        var area = WindowPlacement.WorkAreaOf(this);
        WindowPlacement.Put(this, area.Right - ActualWidth - 8, area.Bottom - ActualHeight - 8);
    }
}
