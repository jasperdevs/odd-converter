using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using OddConverter.Engine;
using OddConverter.UI;
using OddConverter.WindowTests;
using Xunit;

namespace OddConverter.Desktop.Tests;

/// <summary>What someone may do in the window in an order that is not the usual one.</summary>
public class MainWindowTests
{
    private static void With(string scene, Action<MainWindow> test) => AppThread.Run(() =>
    {
        AppThread.UseLook(mac: false, dark: false);
        var window = (MainWindow)Scenes.Open(scene, AppThread.WaitFor);
        try
        {
            test(window);
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
    });

    private static Button? Convert(MainWindow window) => All(window).OfType<Button>().FirstOrDefault(button => AutomationProperties.GetName(button) == "Convert" || button.Content as string == "Convert" || button.Content is TextBlock { Text: "Convert" });

    private static IEnumerable<DependencyObject> All(DependencyObject from)
    {
        yield return from;
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            foreach (var one in All(child))
                yield return one;
    }

    [Fact]
    public void A_file_that_was_added_and_taken_out_again_changes_nothing() => With("Done", window =>
    {
        Assert.Null(Convert(window));
        string more = Path.Combine(Services.AppPaths.Data, "files", "More.png");
        File.Copy(Path.Combine(Services.AppPaths.Data, "files", "Small.png"), more, overwrite: true);
        window.Add([more]);
        AppThread.WaitFor(() => !window.IsBusy);
        Assert.NotNull(Convert(window));
        var group = window.Groups.First(group => group.Items.Exists(item => item.Source.Path == more));
        group.Remove(group.Items.First(item => item.Source.Path == more));
        AppThread.Settle();
        Assert.Null(Convert(window));
        window.ConvertForTest();
        AppThread.WaitFor(() => !window.IsBusy);
        Assert.All(window.Groups, group => Assert.False(group.IsLocked));
    });

    [Fact]
    public void A_wrong_number_is_forgotten_with_its_field() => With("Options", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var target = All(group.View).OfType<ComboBox>().First(box => AutomationProperties.GetName(box) == "Convert to");
        target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "jpg" or "webp" });
        AppThread.Settle();
        TextBox Quality() => All(group.View).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Quality, 1 to 100");
        Quality().Text = "0";
        Assert.False(group.IsReady);
        Assert.False(Convert(window)!.IsEnabled);
        var preset = All(group.View).OfType<ComboBox>().First(box => AutomationProperties.GetName(box) == "Quality and size");
        preset.SelectedItem = preset.Items.OfType<ComboBoxItem>().First(item => item.Tag as string == "Fit into a size");
        AppThread.Settle();
        Assert.True(group.IsReady);
        Assert.True(Convert(window)!.IsEnabled);
    });

    [Fact]
    public void Files_that_come_one_by_one_keep_the_reasons_of_the_earlier_ones() => With("Damaged", window =>
    {
        int before = Texts(window).Count(text => text.Contains("Empty.jpg", StringComparison.Ordinal));
        Assert.Equal(1, before);
        window.Add([Path.Combine(Services.AppPaths.Data, "files", "Holiday 01.jpg")], isMore: true);
        AppThread.WaitFor(() => !window.IsBusy);
        Assert.Contains(Texts(window), text => text.Contains("Empty.jpg", StringComparison.Ordinal));
        window.Add([Path.Combine(Services.AppPaths.Data, "files", "Holiday 01.jpg")]);
        AppThread.WaitFor(() => !window.IsBusy);
        Assert.DoesNotContain(Texts(window), text => text.Contains("Empty.jpg", StringComparison.Ordinal));
    });

    [Fact]
    public void What_was_chosen_stays_when_files_come_and_go() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        ComboBox Preset() => Choice(group, "Quality and size");
        string other = Preset().Items.OfType<ComboBoxItem>().Last().Tag as string ?? "";
        Assert.NotEqual(other, (Preset().SelectedItem as ComboBoxItem)!.Tag);
        Preset().SelectedItem = Preset().Items.OfType<ComboBoxItem>().Last();
        string more = Path.Combine(Services.AppPaths.Data, "files", "One more.png");
        File.Copy(Path.Combine(Services.AppPaths.Data, "files", "Recipe.png"), more, overwrite: true);
        window.Add([more]);
        AppThread.WaitFor(() => !window.IsBusy && group.Items.Exists(item => item.Source.Path == more));
        Assert.Equal(other, (Preset().SelectedItem as ComboBoxItem)!.Tag);
        group.Remove(group.Items.First(item => item.Source.Path == more));
        Assert.Equal(other, (Preset().SelectedItem as ComboBoxItem)!.Tag);
    });

    [Fact]
    public void The_keyboard_stays_where_it_was_after_a_choice() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var before = Choice(group, "Convert to");
        Assert.True(before.Focus());
        before.SelectedItem = before.Items.OfType<ComboBoxItem>().Last(item => item != before.SelectedItem);
        AppThread.Settle();
        var after = Choice(group, "Convert to");
        Assert.NotSame(before, after);
        Assert.True(after.IsKeyboardFocusWithin);
    });

    [Fact]
    public void A_switch_that_did_not_work_goes_back_and_says_so() => AppThread.Run(() =>
    {
        int tries = 0;
        var toggle = Parts.TrySwitch(false, _ => ++tries > 1);
        toggle.IsChecked = true;
        Assert.False(toggle.IsChecked);
        Assert.Equal("It did not work", toggle.OffContent);
        Assert.Equal(1, tries);
        toggle.IsChecked = true;
        Assert.True(toggle.IsChecked);
        Assert.Equal("On", toggle.OnContent);
    });

    private static ComboBox Choice(FileGroup group, string name) => All(group.View).OfType<ComboBox>().First(box => AutomationProperties.GetName(box) == name);

    private static IEnumerable<string> Texts(MainWindow window) => All(window).OfType<TextBlock>().Select(text => text.Text);
}
