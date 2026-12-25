using System.Windows;
using System.Windows.Controls;
using OddSnap.Helpers;
using OddSnap.UI;

namespace OddConverter.UI;

internal sealed class MainWindow : Window
{
    public MainWindow()
    {
        Title = "OddConverter";
        Width = 720;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = UiChrome.UiFontFamily;
        SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        Content = new StackPanel { Margin = WindowParts.Edge, Children = { WindowParts.Heading("Drop files here", first: true), WindowParts.Answer("Add files", () => { }, does: true) } };
        OddSnapWindowChrome.BlendTitleBar(this);
    }
}
