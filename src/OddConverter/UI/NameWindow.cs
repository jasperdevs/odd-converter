using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;

namespace OddConverter.UI;

/// <summary>Asks how a preset should be called.</summary>
internal sealed class NameWindow : Window
{
    private readonly Wpf.Ui.Controls.TextBox _name;
    private bool _isDone;

    public NameWindow(string suggested)
    {
        Title = Parts.T("Save as preset");
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var about = Parts.Words(Parts.T("It is in this list from then on, with everything that is chosen now."), quiet: true);
        about.Margin = new Thickness(0, 0, 0, 12);
        _name = new Wpf.Ui.Controls.TextBox { Text = suggested, MaxLength = 40, Height = Sizes.ControlHeight, Padding = new Thickness(10, 4, 10, 4), ClearButtonEnabled = false, FontSize = Sizes.Text, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_name, Parts.T("Name"));
        var save = WindowParts.Answer("Save", () => { _isDone = true; Close(); }, does: true);
        save.IsDefault = true;
        _name.TextChanged += (_, _) => Follow();
        Follow();
        var layout = new StackPanel { Children = { new StackPanel { Margin = WindowParts.Edge, Children = { about, _name } }, WindowParts.Footer(null, WindowParts.Answer("Cancel", Close, cancels: true), save) } };
        Content = layout;
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
        Parts.Dress(this, layout);

        void Follow()
        {
            string name = _name.Text.Trim();
            save.IsEnabled = name.Length > 0;
            // Nobody should lose a preset because two have the same name.
            save.Content = Parts.T(Preferences.Current.Presets.Exists(other => name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)) ? "Replace" : "Save");
        }
    }

    /// <returns>Null when it was closed without one.</returns>
    public static string? Ask(Window? owner, string suggested)
    {
        var window = new NameWindow(suggested) { Owner = owner };
        window.ShowDialog();
        return window._isDone ? window._name.Text.Trim() : null;
    }
}
