using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using OddConverter.Services;
using OddConverter.UI;
using OddSnap.Helpers;
using OddSnap.Services;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddSnap.UI;

/// <summary>
/// A small message in the corner, once after an update. It shows the notes of the release on GitHub (ReleaseNotes). An
/// update without notes shows nothing. After OddSnap's window of the same name, which the shared title bars look for.
/// </summary>
internal sealed class WhatsNewWindow : Window
{
    internal WhatsNewWindow(IReadOnlyList<ReleaseNote> notes)
    {
        Title = Parts.T("What's new in OddConverter");
        Width = Sizes.DialogWidth;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false; // it must not take the keyboard from what someone is doing
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = UiChrome.UiFontFamily;
        OddSnapWindowChrome.Apply(this);
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var logo = new Image { Source = Parts.Logo, Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0) };
        var title = Parts.Words(Title, Sizes.Subtitle);
        title.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        DockPanel.SetDock(logo, Dock.Left);
        var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        foreach (var note in notes)
            list.Children.Add(Show(note, list.Children.Count == 0));

        var answers = new WrapPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        // These texts are long in some languages, and may need a second line.
        foreach (var answer in WindowParts.InOrder(
            WindowParts.Answer("Don't show again", () => { Preferences.Change(to => to.ShowNewsAfterUpdate = false); Close(); }),
            WindowParts.Answer("Website", () => { Opener.Page(Links.Website); Close(); }),
            WindowParts.Answer("Close", Close, does: true, cancels: true)))
        {
            ((FrameworkElement)answer).Margin = new Thickness(8, 8, 0, 0);
            answers.Children.Add(answer);
        }

        var content = new Border
        {
            Padding = new Thickness(24, 20, 24, 20),
            Child = new StackPanel
            {
                Children =
                {
                    new DockPanel { Margin = new Thickness(0, 0, 0, 16), Children = { logo, title } },
                    new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
                    answers,
                },
            },
        };
        Content = content;
        Parts.Float(this, content);
        LocalizationService.SetIsLeftToRight(list, true); // the notes are in English
        LocalizationService.ApplyTo(this);
        UiScale.ApplyToWindow(this, content, scaleWindowBounds: true);
        SizeChanged += (_, _) => PutInCorner();
        Loaded += (_, _) => PutInCorner();
    }

    private static UIElement Show(ReleaseNote note, bool isFirst)
    {
        var text = new TextBlock { FontSize = Sizes.Text, TextWrapping = TextWrapping.Wrap };
        if (note.IsHeading)
        {
            text.Text = note.Text;
            text.FontWeight = FontWeights.SemiBold;
            text.Margin = new Thickness(0, isFirst ? 0 : 8, 0, 8);
            AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level2);
            return text;
        }

        if (note.Label.Length > 0)
            text.Inlines.Add(new Run(note.Label + " ") { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new Run(note.Text));
        var dot = new TextBlock { Text = "•", FontSize = Sizes.Text, Width = 16 };
        DockPanel.SetDock(dot, Dock.Left);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { dot, text } };
    }

    /// <summary>Shows it once after an update. Someone new has seen nothing older, so nothing is new for them.</summary>
    internal static async Task ShowIfDueAsync(string version, bool isNewHere)
    {
        if (Preferences.Current.LastNewsSeen == version)
            return;
        if (isNewHere || Preferences.Current.LastNewsSeen.Length == 0 || !Preferences.Current.ShowNewsAfterUpdate)
        {
            Preferences.Change(to => to.LastNewsSeen = version);
            return;
        }

        try
        {
            var notes = await Updates.LoadNotesAsync(version);
            Preferences.Change(to => to.LastNewsSeen = version);
            if (notes.Count > 0)
                new WhatsNewWindow(notes).Show();
        }
        catch (Exception ex)
        {
            Log.Warning("whats-new", ex.Message); // no connection: it comes at the next start
        }
    }

    private void PutInCorner()
    {
        var area = WindowPlacement.WorkAreaOf(this);
        WindowPlacement.Put(this, area.Right - ActualWidth - 16, area.Bottom - ActualHeight - 16);
    }
}
