using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using OddConverter.Services;
using OddConverter.UI;
using OddSnap.Presentation;
using Xunit;

namespace OddConverter.Windows.Tests;

/// <summary>
/// Lets somebody use the app without a screen, step by step: whoever has not read the code gets it and a list of everyday
/// jobs, and says where it got hard. ODDCONVERTER_SESSION names a folder. Steps are read from 1.txt, 2.txt and so on in
/// it, one in each line, and answered with pictures of all windows (1-window.png) and what is in them (1-answer.txt):
/// <code>
/// add C:\files\photo.heic          drops a file or a folder on the window
/// click Convert                    also "click Remove #2" for the second one with this name
/// choose Convert to = PNG          also "choose Convert to #2 = PNG"
/// type Start = 0:05
/// wait                             until everything is converted
/// size 1200 800
/// quit
/// </code>
/// </summary>
public class Session
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("ODDCONVERTER_SESSION");

    // These would open something of the system, or change it.
    private static readonly string[] Refused = ["Add files", "Choose files", "Add folder", "Choose folder", "Copy", "Show in the right-click menu", "Use in the terminal", "Language"];

    private MainWindow _main = null!;
    private StringBuilder _said = new();

    [Fact]
    public void Runs()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(Folder), "Only when somebody uses it.");
        var app = WindowLookTests.Windows.Value;
        app.Invoke(() =>
        {
            app.UnhandledException += (_, problem) => // as the app does it
            {
                _said.AppendLine($"(OddConverter made a mistake: {problem.Exception})");
                problem.Handled = true;
            };
            Opener.Instead = what => _said.AppendLine($"(opens {what})");
            Theme.Refresh();
            WindowLookTests.SetTheme(Theme.IsDark); // as the app itself would look here
            _main = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, ShowActivated = false };
            _main.Show();
        });
        var last = DateTime.UtcNow;
        for (int number = 1; DateTime.UtcNow - last < TimeSpan.FromMinutes(15);)
        {
            string file = Path.Combine(Folder!, $"{number}.txt");
            if (!File.Exists(file))
            {
                Thread.Sleep(200);
                continue;
            }

            Thread.Sleep(100); // it is written completely by then
            string[] steps = File.ReadAllLines(file);
            foreach (var step in steps.Select(step => step.Trim()).Where(step => step.Length > 0))
            {
                if (step == "quit")
                    return;
                Do(app, step);
            }

            Answer(app, number++);
            last = DateTime.UtcNow;
        }
    }

    private void Do(Dispatcher app, string step)
    {
        var (word, rest) = step.IndexOf(' ') is > 0 and var at ? (step[..at], step[(at + 1)..].Trim()) : (step, "");
        if (word == "wait")
        {
            for (int i = 0; i < 1500 && app.Invoke(() => _main.IsBusy); i++)
                Thread.Sleep(200);
        }
        else
        {
            // Not waited for: a window that asks something only comes back when it is answered.
            app.BeginInvoke(() =>
            {
                try { Do(word, rest); }
                catch (Exception ex) { _said.AppendLine($"(\"{step}\" did not work: {ex.Message})"); }
            });
        }

        Thread.Sleep(700);
        // What shows how large something gets needs a moment.
        for (int i = 0; i < 100 && app.Invoke(() => _main.Groups.Any(group => group.IsGuessing) || All<EditWindow>().Any(edit => !edit.IsReadyForTest)); i++)
            Thread.Sleep(200);
    }

    private void Do(string word, string rest)
    {
        var (name, value) = rest.IndexOf('=') is > 0 and var at && word is "choose" or "type" ? (rest[..rest.IndexOf('=')].Trim(), rest[(rest.IndexOf('=') + 1)..].Trim()) : (rest, "");
        if (Refused.Any(no => name.StartsWith(no, StringComparison.OrdinalIgnoreCase)) || word == "choose" && value.EndsWith("...", StringComparison.Ordinal) && !value.StartsWith("Save as", StringComparison.Ordinal))
        {
            _said.AppendLine($"(\"{rest}\" is there and works, but not in this session. It would open or change something of the system. To add files, use add.)");
            return;
        }

        switch (word)
        {
            case "add":
                _main.Add([rest]);
                break;
            case "size":
                var sizes = rest.Split(' ').Select(size => double.Parse(size, CultureInfo.InvariantCulture)).ToArray();
                (_main.Width, _main.Height) = (sizes[0], sizes[1]);
                break;
            case "click":
                Click(Find<FrameworkElement>(name, one => one is ButtonBase or MenuItem or Expander));
                break;
            case "choose":
                var list = Usable(Find<ComboBox>(name, _ => true));
                int index = list.Items.Cast<object>().ToList().FindIndex(item => TextOf(item).StartsWith(value, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    throw new InvalidOperationException($"there is no {value} in it");
                list.SelectedIndex = index;
                break;
            case "type":
                Usable(Find<TextBox>(name, _ => true)).Text = value;
                break;
            default:
                throw new InvalidOperationException("nobody knows this step");
        }
    }

    private static T Usable<T>(T what) where T : FrameworkElement => what.IsEnabled && what.IsHitTestVisible ? what : throw new InvalidOperationException("it is grey");

    private static void Click(FrameworkElement what)
    {
        Usable(what);
        var peer = UIElementAutomationPeer.CreatePeerForElement(what);
        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
            invoke.Invoke();
        else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
            toggle.Toggle();
        else if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider select)
            select.Select();
        else
            throw new InvalidOperationException("it can't be clicked");
    }

    private static T Find<T>(string name, Func<T, bool> fits) where T : FrameworkElement
    {
        int number = 1;
        if (name.LastIndexOf('#') is > 0 and var at && int.TryParse(name[(at + 1)..], out int wanted))
            (name, number) = (name[..at].Trim(), wanted);
        var found = Roots().SelectMany(Within<T>).Where(one => one.IsVisible && fits(one) && NameOf(one).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count >= number ? found[number - 1] : throw new InvalidOperationException(found.Count == 0 ? "nothing has this name" : $"there are only {found.Count} of them");
    }

    /// <summary>The newest window that asks something first, since the others can't be used then.</summary>
    private static List<Visual> Roots()
    {
        var all = PresentationSource.CurrentSources.OfType<PresentationSource>().Select(source => source.RootVisual).Where(root => root is not null).ToList();
        all.Reverse();
        return all;
    }

    private static IEnumerable<T> All<T>() where T : Window => Application.Current.Windows.OfType<T>();

    private static IEnumerable<T> Within<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
                yield return found;
            foreach (var deeper in Within<T>(child))
                yield return deeper;
        }
    }

    private static string NameOf(FrameworkElement one) => AutomationProperties.GetName(one) is { Length: > 0 } name ? name : one switch
    {
        MenuItem item => item.Header?.ToString() ?? "",
        ContentControl { Content: string text } => text,
        _ => string.Join(' ', Within<TextBlock>(one).Select(text => text.Text).Where(text => text.Length > 0 && text[0] is < '\uE000' or > '\uF8FF')),
    };

    private static string TextOf(object item) => item is ComboBoxItem box ? NameOf(box) is { Length: > 0 } name ? name : box.Content switch { string text => text, DependencyObject inside => string.Join(' ', Within<TextBlock>(inside).Select(text => text.Text)), var other => other?.ToString() ?? "" } : item.ToString() ?? "";

    private void Answer(Dispatcher app, int number) => app.Invoke(() =>
    {
        var answer = new StringBuilder();
        int count = 0;
        foreach (var root in Roots().OfType<FrameworkElement>().Where(root => root.IsVisible && root.ActualWidth > 40))
        {
            string picture = $"{number}-{(root is Window window ? "window" : "list")}{(count++ == 0 ? "" : count.ToString(CultureInfo.InvariantCulture))}.png";
            WindowLookTests.Save(root is Window ? (FrameworkElement)VisualTreeHelper.GetChild(root, 0) : root, (root as Window)?.Background, new Size(root.ActualWidth, root.ActualHeight), Path.Combine(Folder!, picture), 1);
            answer.AppendLine($"== {(root as Window)?.Title ?? "a list that is open"} ({picture})");
            foreach (var one in Within<FrameworkElement>(root).Where(one => one.IsVisible && one.ActualWidth > 0))
            {
                string off = one.IsEnabled && one.IsHitTestVisible ? "" : " (grey)";
                if (one is ComboBox list)
                    answer.AppendLine($"[list] {NameOf(list)} = {(list.SelectedItem is { } chosen ? TextOf(chosen) : "")}{off}   of: {string.Join(" | ", list.Items.Cast<object>().Select(TextOf))}");
                else if (one is TextBox box)
                    answer.AppendLine($"[box] {NameOf(box)} = \"{box.Text}\"{off}");
                else if (one is ToggleButton { TemplatedParent: null } toggle)
                    answer.AppendLine($"[{(toggle is RadioButton ? "page" : "switch")}] {NameOf(toggle)}: {(toggle.IsChecked == true ? "on" : "off")}{off}");
                else if (one is ButtonBase { TemplatedParent: null } or MenuItem)
                    answer.AppendLine($"[button] {NameOf(one)}{off}{(one.ToolTip is string tip && tip != NameOf(one) ? $"   ({tip})" : "")}");
                else if (one is TextBlock { Text.Length: > 0 } text && text.Text[0] is < '\uE000' or > '\uF8FF' && !IsInControl(text))
                    answer.AppendLine(((TextBlock)one).Text);
            }
        }

        File.WriteAllText(Path.Combine(Folder!, $"{number}-answer.txt"), _said + answer.ToString());
        _said = new();
    });

    private static bool IsInControl(DependencyObject one)
    {
        for (var above = VisualTreeHelper.GetParent(one); above is not null; above = VisualTreeHelper.GetParent(above))
            if (above is ButtonBase or ComboBox or TextBox or MenuItem)
                return true;
        return false;
    }
}
