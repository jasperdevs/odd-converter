using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shell;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.Toolkit;
using OddSnap.UI;

namespace OddConverter.UI;

/// <summary>Lets the content of a window go up to its top edge, beside the buttons of the window.</summary>
internal static class TitleBar
{
    /// <summary>Since macOS 26 windows with a toolbar have a tall one.</summary>
    public static double Height => !SystemLook.IsMac ? 46 : OddSnapWindowChrome.HasTallTitleBar ? 52 : 36;

    /// <summary>Only macOS 26 has it as a panel with some room around it. Pictures always have it like this.</summary>
    internal static bool HasSidebarToTheEdge { get; set; } = OperatingSystem.IsMacOSVersionAtLeast(27);

    /// <summary>What the red, yellow and green button take.</summary>
    public static double Buttons => OddSnapWindowChrome.HasTallTitleBar ? 86 : 78;

    public static void Extend(Window window) => Extend(window, Height);

    public static void Extend(Window window, double height)
    {
        window.ExtendsIntoTitleBar = true;
        window.TitleBarHeight = height;
        WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = height });
    }
}

internal sealed partial class MainWindow
{
    /// <summary>On a Mac what a window can do is at its top, on the glass of the system.</summary>
    partial void PutToolsOnTop(ref StackPanel? tools)
    {
        if (!SystemLook.IsMac || tools is null)
            return;
        TitleBar.Extend(this);
        double scale = UiScale.Current;
        var title = Parts.Words(Title, wraps: false);
        title.FontWeight = FontWeights.SemiBold;
        if (tools.Children.Count > 1)
        {
            var settings = tools.Children[0];
            tools.Children.RemoveAt(0);
            tools.Children.Add(settings); // it is the last one there
        }

        tools.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(tools, Dock.Right);
        // It has the same height at every scale. Without the tall title bar the buttons of the window are 14 from the top.
        var bar = new Border { MinHeight = TitleBar.Height / scale, Padding = new Thickness(TitleBar.Buttons / scale, 0, 12, OddSnapWindowChrome.HasTallTitleBar ? 0 : 7 / scale), Child = new DockPanel { Children = { tools, title } } };
        bar.SetResourceReference(Border.BackgroundProperty, "SidebarBackgroundBrush");
        LocalizationService.SetIsLeftToRight(bar, true);
        _top.Content = bar;
        tools = null;
    }
}

public sealed partial class SettingsWindow
{
    /// <summary>
    /// As in OddSnap: in macOS 26 it is a panel with some room around it. Before and after, it is the left side of the window, as in GNOME.
    /// </summary>
    partial void PutSidebarOnGlass(bool narrow)
    {
        TitleBar.Extend(this);
        var glass = Desktop.Current.Glass;
        bool panel = glass == GlassKind.Liquid && !TitleBar.HasSidebarToTheEdge;
        SidebarPane.SetResourceReference(Border.BackgroundProperty, "SidebarBackgroundBrush");
        SidebarPane.CornerRadius = new CornerRadius(panel ? 18 : 0);
        SidebarPane.Margin = new Thickness(panel ? 8 : 0);
        SidebarPane.Padding = new Thickness(10, !SystemLook.IsMac ? 10 : panel ? 46 : glass == GlassKind.Liquid ? 52 : 40, 10, 0);
        // The page starts beside the buttons of the window, or below them.
        // There the search is the first thing in it, under the buttons of the window.
        if (SystemLook.IsMac && Sidebar.Children.IndexOf(SearchPlace) > 0)
        {
            Sidebar.Children.Remove(SearchPlace);
            Sidebar.Children.Insert(0, SearchPlace);
            SearchBox.Height = 28;
        }

        PageHost.Margin = new Thickness(0, narrow && SystemLook.IsMac ? TitleBar.Height / UiScale.Current - 8 : 4, 0, 0);
    }
}
