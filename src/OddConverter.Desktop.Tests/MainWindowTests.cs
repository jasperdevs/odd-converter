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
        preset.SelectedItem = preset.Items.OfType<ComboBoxItem>().First(item => item.Tag as string == "Fit into a file size");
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
        ComboBoxItem Last() => Preset().Items.OfType<ComboBoxItem>().Last(item => item.Tag as string != "+");
        string other = Last().Tag as string ?? "";
        Assert.NotEqual(other, (Preset().SelectedItem as ComboBoxItem)!.Tag);
        Preset().SelectedItem = Last();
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
    public void One_file_can_become_something_else_than_the_others() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var (first, second) = (group.Items[0], group.Items[1]);
        first.Target = Formats.WebP;
        second.Edit = new Edit { Turn = 90, Crop = Crop.Parse("1:1") };
        Assert.Equal("90° · Cropped 1:1", second.Changes(group.Target));
        Assert.Equal((Formats.WebP, group.Target, second.Edit), (group.JobFor(first, 1).Target, group.JobFor(second, 2).Target, group.JobFor(second, 2).Options.Edit));
        // The command for a script says the same.
        var commands = group.AsCommands().ToList();
        Assert.Equal(3, commands.Count);
        Assert.Contains(commands, command => command.Contains("--to webp", StringComparison.Ordinal) && command.Contains(first.Source.Name, StringComparison.Ordinal));
        Assert.Contains(commands, command => command.Contains("--turn right --crop 1:1", StringComparison.Ordinal) && command.Contains(second.Source.Name, StringComparison.Ordinal));
    });

    [Fact]
    public void Own_presets_are_in_the_list_and_bring_everything_back() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        try
        {
            Services.Preferences.Change(to => to.Presets = [new Services.Choices { Name = "For the shop", For = "picture", To = "webp", Way = "Smaller file", Side = "1200", RemoveDetails = true }]);
            group.Rebuild();
            var ways = Choice(group, "Quality and size");
            ways.SelectedItem = ways.Items.OfType<ComboBoxItem>().First(item => item.Content as string == "For the shop");
            AppThread.Settle();
            Assert.Equal((Formats.WebP, 1200, Quality.Small, true), (group.Target, group.Options().MaxPixels, group.Options().Quality, group.Options().RemoveDetails));
            Assert.Equal("For the shop", (Choice(group, "Quality and size").SelectedItem as ComboBoxItem)!.Content);
            var again = Choice(group, "Quality and size");
            again.SelectedItem = again.Items.OfType<ComboBoxItem>().First(item => item.Tag as string == "Good quality");
            AppThread.Settle();
            Assert.Null(group.Options().MaxPixels);
        }
        finally
        {
            Services.Preferences.Change(to => to.Presets = []);
        }
    });

    [Fact]
    public void Files_that_come_while_others_are_converted_are_next() => With("Files", window =>
    {
        foreach (var group in window.Groups.Where(group => group.Kind != Kind.Picture).ToList())
            foreach (var item in group.Items.ToList())
                group.Remove(item);
        var running = window.ConvertForTest();
        string more = Path.Combine(Services.AppPaths.Data, "files", "Late.png");
        File.Copy(Path.Combine(Services.AppPaths.Data, "files", "Holiday 02.jpg"), more, overwrite: true);
        window.Add([more]);
        AppThread.WaitFor(() => running.IsCompleted && !window.IsBusy);
        Assert.Contains(window.Groups[0].Items, item => item.Source.Path == more);
        // Whether it came in time or not, it was not lost, and nobody is asked twice for what is done.
        Assert.All(window.Groups[0].Items.Where(item => item.Source.Path != more), item => Assert.True(item.State is State.Done or State.Skipped, item.State.ToString()));
    });

    [Fact]
    public void Settings_can_change_while_files_are_converted() => With("Files", window =>
    {
        foreach (var group in window.Groups.Where(group => group.Kind != Kind.Picture).ToList())
            foreach (var item in group.Items.ToList())
                group.Remove(item);
        try
        {
            var running = window.ConvertForTest();
            Assert.True(window.IsBusy);
            Services.Preferences.Change(to => to.NamePattern = "Meanwhile {name}");
            window.Groups[0].FollowNames();
            Assert.All(window.Groups[0].Items, item => Assert.NotNull(item.Job));
            AppThread.WaitFor(() => running.IsCompleted && !window.IsBusy);
            Assert.All(window.Groups[0].Items, item => Assert.True(item.State is State.Done or State.Skipped, item.State.ToString()));
        }
        finally
        {
            Services.Preferences.Change(to => to.NamePattern = null);
        }
    });

    [Fact]
    public void A_name_that_is_taken_is_not_promised() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        foreach (var item in group.Items.ToList())
            item.Target = null;
        string taken = Path.Combine(Path.GetDirectoryName(group.Items[0].Source.Path)!, "Trip" + group.Target.Extension);
        File.WriteAllText(taken, "");
        try
        {
            group.OpenMore();
            All(group.View).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Names").Text = "Trip";
            AppThread.WaitFor(() => Texts(window).Any(text => text.EndsWith("Trip (2), Trip (3), …", StringComparison.Ordinal)));
        }
        finally
        {
            File.Delete(taken);
        }
    });

    [Fact]
    public void What_is_chosen_stays_when_a_file_is_taken_out() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var jpg = group.Items.First(item => item.Source.Format == Formats.Jpg);
        foreach (var item in group.Items.ToList())
            item.Target = null;
        string more = Path.Combine(Services.AppPaths.Data, "files", "Another.png");
        File.Copy(Path.Combine(Services.AppPaths.Data, "files", "Recipe.png"), more, overwrite: true);
        window.Add([more]);
        AppThread.WaitFor(() => !window.IsBusy);
        group.Choose(Formats.Jpg);
        AppThread.Settle();
        string way = group.Chosen.Way!;
        foreach (var item in group.Items.Where(item => item != jpg).ToList())
            group.Remove(item);
        AppThread.Settle();
        Assert.Equal((Formats.Jpg, way), (group.Target, group.Chosen.Way));
        Assert.Equal(Formats.Jpg, (Choice(group, "Convert to").SelectedItem as ComboBoxItem)!.Tag);
    });

    [Fact]
    public void The_size_gets_a_line_of_its_own_when_there_is_no_room_beside_the_choices() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        group.OpenMore();
        var size = All(group.View).OfType<TextBlock>().First(text => text.Text.Contains(" MB", StringComparison.Ordinal) || text.Text.Contains(" KB", StringComparison.Ordinal));
        double before = Top();
        All(group.View).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Names").Text = new string('W', 60);
        AppThread.Settle();
        Assert.True(Top() > before + 8);
        Assert.InRange(size.ActualWidth, 1, group.View.ActualWidth);
        double Top() => size.TranslatePoint(default, group.View).Y;
    });

    [Fact]
    public void A_file_keeps_its_own_format_when_the_list_gets_another() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var own = group.Items[0];
        own.Target = Formats.Tiff;
        group.Choose(Formats.WebP);
        AppThread.Settle();
        Assert.Equal((Formats.Tiff, Formats.WebP), (group.JobFor(own, 1).Target, group.JobFor(group.Items[1], 2).Target));
        group.Choose(Formats.Tiff);
        Assert.Null(own.Target);
        own.Target = Formats.WebP;
        // Of a PDF of all of them, none is missing.
        group.Choose(Formats.Pdf);
        Assert.Null(own.Target);
        AppThread.Settle();
    });

    [Fact]
    public void What_has_the_format_already_is_said_before() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var png = group.Items.First(item => item.Source.Format == Formats.Png);
        foreach (var item in group.Items.ToList())
            item.Target = null;
        group.Choose(Formats.Jpg);
        group.Choose(Formats.Png);
        AppThread.WaitFor(() => !group.IsGuessing);
        Assert.Equal("It is PNG already.", png.Ahead!.ToString());
        Assert.All(group.Items.Where(item => item != png), item => Assert.NotEqual("It is PNG already.", item.Ahead?.ToString()));
    });

    [Fact]
    public void Files_are_counted_through_all_lists_and_the_lists_say_so() => With("Files", window =>
    {
        try
        {
            Services.Preferences.Change(to => to.NamePattern = "Film {number}");
            AppThread.WaitFor(() => !window.Groups.Any(group => group.IsGuessing));
            int before = window.Groups[0].Items.Count;
            Assert.True(before > 0 && window.Groups.Count > 1);
            Assert.Contains(Texts(window), text => text.EndsWith(" · Film 1", StringComparison.Ordinal));
            Assert.Contains(Texts(window), text => text.EndsWith($" · Film {before + 1}", StringComparison.Ordinal));
        }
        finally
        {
            Services.Preferences.Change(to => to.NamePattern = null);
        }
    });

    [Fact]
    public void The_way_that_was_chosen_comes_back_with_a_format_that_has_it() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        group.Choose(Formats.WebP);
        group.ChooseWay(Services.Preset.Small.Name);
        foreach (var between in new[] { Formats.Png, Formats.Tiff })
        {
            group.Choose(between);
            Assert.NotEqual(Services.Preset.Small.Name, group.Chosen.Way);
            group.Choose(Formats.WebP);
            Assert.Equal(Services.Preset.Small.Name, group.Chosen.Way);
        }
    });

    [Fact]
    public void What_waits_can_not_become_something_else_while_others_are_converted() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var item = group.Items[0];
        var job = item.Job = group.JobFor(item, 1);
        group.Lock(true);
        group.ChooseTarget(item, Formats.Tiff);
        Assert.Equal((job, null), (item.Job, item.Target));
        group.Lock(false);
        item.Job = null;
    });

    [Fact]
    public void No_locations_from_now_on_is_also_for_what_waits() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var (waits, works) = (group.Items[0], group.Items[1]);
        (waits.Job, works.Job) = (group.JobFor(waits, 1), group.JobFor(works, 2));
        works.Job.Pretend(0.5);
        group.RemoveLocationsFromNow();
        Assert.Equal((true, false), (waits.Job.Options.RemoveLocation, works.Job.Options.RemoveLocation));
        (waits.Job, works.Job) = (null, null);
    });

    [Fact]
    public void What_is_done_with_its_location_is_not_done_once_all_go_without() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var (with, without) = (group.Items[0], group.Items[1]);
        (with.Job, without.Job) = (group.JobFor(with, 1), group.JobFor(without, 2));
        without.Job.RemoveLocation();
        with.Job.Pretend(1);
        without.Job.Pretend(1);
        Assert.Equal((State.Done, State.Done), (with.State, without.State));
        Services.Preferences.Change(now => now.RemoveLocation = true);
        try
        {
            Assert.Equal((State.Waiting, State.Done), (with.State, without.State));
        }
        finally
        {
            Services.Preferences.Change(now => now.RemoveLocation = false);
        }

        Assert.Equal(State.Waiting, without.State);
    });

    [Fact]
    public void A_format_of_its_own_comes_back_after_all_were_one() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        group.Choose(Formats.Png);
        group.ChooseTarget(group.Items[0], Formats.WebP);
        group.Choose(Formats.Pdf);
        Assert.True(group.BecomesOne);
        Assert.Null(group.Items[0].Target);
        group.Choose(Formats.Jpg);
        Assert.Equal(Formats.WebP, group.Items[0].Target);
    });

    [Fact]
    public void To_join_videos_is_beside_their_format() => With("Files", window =>
    {
        var film = window.Groups.First(group => group.Kind == Kind.Video);
        string more = Path.Combine(Services.AppPaths.Data, "files", "Second film.mp4");
        File.Copy(film.Items[0].Source.Path, more, overwrite: true);
        window.Add([more]);
        AppThread.WaitFor(() => !window.IsBusy && film.Items.Exists(item => item.Source.Path == more));
        void Take(string name)
        {
            var target = Choice(film, "Convert to");
            target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => (string)item.Content == name);
        }

        Take("One MP4");
        Assert.Equal((Formats.Mp4, true, true), (film.Target, film.BecomesOne, film.Options().Join));
        Assert.Equal("One MP4", (Choice(film, "Convert to").SelectedItem as ComboBoxItem)!.Content);
        Take("MP4");
        Assert.Equal((Formats.Mp4, false, false), (film.Target, film.BecomesOne, film.Options().Join));
    });

    [Fact]
    public void One_file_shows_the_format_that_it_becomes() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var last = group.Items[^1];
        last.Target = Formats.Avif;
        foreach (var item in group.Items.Where(item => item != last).ToList())
            group.Remove(item);
        Assert.Equal((Formats.Avif, null), (group.Target, last.Target));
        Assert.Equal(Formats.Avif, (Choice(group, "Convert to").SelectedItem as ComboBoxItem)!.Tag);
    });

    [Fact]
    public void What_is_wrong_is_said_in_words() => With("Options", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var side = All(group.View).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Longest side, in pixels");
        side.Text = "abc";
        Assert.Contains(Texts(window), text => text.Contains("16 to 30,000", StringComparison.Ordinal));
        side.Text = "1200";
        Assert.DoesNotContain(Texts(window), text => text.Contains("16 to 30,000", StringComparison.Ordinal));
        Assert.Equal(1200, group.Options().MaxPixels);
    });

    [Fact]
    public void The_first_start_does_what_is_chosen_and_closing_it_nothing() => AppThread.Run(() =>
    {
        AppThread.UseLook(mac: false, dark: false);
        string home = Path.Combine(Services.AppPaths.Data, "home of the first start");
        Services.FileMenu.Root = home;
        try
        {
            var closed = (StartWindow)Scenes.Open("Start", AppThread.WaitFor);
            Assert.True(closed.FileMenuSwitch.IsChecked);
            closed.Close();
            Assert.False(Services.FileMenu.IsOn);
            var postponed = (StartWindow)Scenes.Open("Start", AppThread.WaitFor);
            postponed.Postpone();
            Assert.True(postponed.IsPostponed);
            Assert.False(Services.FileMenu.IsOn);
            var without = (StartWindow)Scenes.Open("Start", AppThread.WaitFor);
            without.FileMenuSwitch.IsChecked = false;
            without.Begin();
            Assert.False(Services.FileMenu.IsOn);
            var begun = (StartWindow)Scenes.Open("Start", AppThread.WaitFor);
            begun.Begin();
            Assert.False(begun.IsVisible);
            Assert.True(Services.FileMenu.IsOn);
            Assert.True(Services.FileMenu.TrySet(false));
        }
        finally
        {
            Services.FileMenu.Root = null;
        }
    });

    [Fact]
    public void Every_setting_can_be_found() => AppThread.Run(() =>
    {
        AppThread.UseLook(mac: false, dark: false);
        var window = (SettingsWindow)Scenes.Open("Settings", AppThread.WaitFor);
        try
        {
            window.SearchForTest("g");
            Assert.Empty(window.FoundForTest);
            foreach (var (typed, title, page) in new[] { ("scale", "UI scale", 0), ("right-click", "Show in the right-click menu", 0), ("graphics", "Use the graphics card", 1), ("names", "Names", 1), ("licenses", "Licenses", 2), ("terminal", "Use in the terminal", 0) })
            {
                window.SearchForTest(typed);
                Assert.Equal(title, window.FoundForTest[0]);
                window.GoToFirstForTest();
                AppThread.Settle();
                Assert.True(window.Pages[page].IsChecked);
            }

            window.SearchForTest("xyzzy");
            Assert.Equal([""], window.FoundForTest);
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
    });

    [Fact]
    public void What_is_chosen_for_the_list_is_for_all_of_them() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        group.Items[0].Target = Formats.WebP;
        group.Items[1].Target = Formats.Avif;
        var target = Choice(group, "Convert to");
        target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "pdf" });
        AppThread.Settle();
        Assert.True(group.BecomesOne);
        Assert.All(group.Items, item => Assert.True(group.JobFor(item, 1).IsPart, item.Source.Name));
    });

    [Fact]
    public void A_name_is_only_for_the_files_it_was_typed_for() => With("Options", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var others = window.Groups.First(other => other != group);
        All(group.View).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Names").Text = "Holiday {number}";
        Assert.Equal("Holiday {number}", group.JobFor(group.Items[0], 7, 9).Options.NamePattern);
        Assert.Equal(1, group.JobFor(group.Items[0], 7, 9).Options.Number);
        Assert.Contains(Texts(window), text => text.EndsWith("Holiday 1", StringComparison.Ordinal));
        Assert.Null(others.JobFor(others.Items[0], 1).Options.NamePattern);
        Assert.Null(Services.Preferences.Current.NamePattern);
    });

    [Fact]
    public void The_names_are_said_before_the_work() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        group.OpenMore();
        var names = All(group.View).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Names");
        names.Text = "Trip";
        Assert.Contains(Texts(window), text => text.EndsWith("Trip, Trip (2), …", StringComparison.Ordinal));
        Assert.Contains(Texts(window), text => text.Contains("{number} counts", StringComparison.Ordinal));
        names.Text = "{date} {name}";
        AppThread.WaitFor(() => Texts(window).Any(text => text.EndsWith($"{File.GetLastWriteTime(group.Items[0].Source.Path):yyyy-MM-dd} Holiday 01", StringComparison.Ordinal)));
        names.Text = "{name";
        Assert.False(group.IsReady);
        names.Text = "";
        Assert.True(group.IsReady);
    });

    [Fact]
    public void Every_picture_in_the_list_is_seen_small() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        AppThread.WaitFor(() => group.Items[0].Small is not null);
        Assert.InRange(group.Items[0].Small!.PixelWidth, 1, 96);
    });

    [Fact]
    public void The_picture_taken_from_a_video_is_the_one_that_is_shown() => AppThread.Run(() =>
    {
        Assert.SkipUnless(Ffmpeg.IsReady, "It needs FFmpeg.");
        AppThread.UseLook(mac: false, dark: false);
        var window = (EditWindow)Scenes.Open("Cut", AppThread.WaitFor);
        try
        {
            var target = All(window).OfType<ComboBox>().First(box => AutomationProperties.GetName(box) == "Convert to");
            target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "jpg" });
            window.PlayForTest();
            AppThread.WaitFor(() => window.PositionForTest > TimeSpan.FromSeconds(3));
            window.PlayForTest();
            Assert.Equal(window.PositionForTest, window.Moment);
            Assert.InRange(window.Moment!.Value.TotalSeconds, 3, 11.9);
            Assert.Equal(Edit.Time(Edit.Rounded(window.Moment.Value)), new FileItem(Source.Open(Path.Combine(Services.AppPaths.Data, "files", "Skate park.mp4"))) { Edit = window.Edit, Moment = window.Moment }.Changes(Formats.Jpg));
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
    });

    [Fact]
    public void Who_pauses_a_video_and_then_wants_a_picture_gets_that_one() => AppThread.Run(() =>
    {
        Assert.SkipUnless(Ffmpeg.IsReady, "It needs FFmpeg.");
        AppThread.UseLook(mac: false, dark: false);
        var window = (EditWindow)Scenes.Open("Cut", AppThread.WaitFor);
        try
        {
            window.PlayForTest();
            AppThread.WaitFor(() => window.PositionForTest > TimeSpan.FromSeconds(3));
            window.PlayForTest();
            var at = window.PositionForTest;
            var target = All(window).OfType<ComboBox>().First(box => AutomationProperties.GetName(box) == "Convert to");
            target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "jpg" });
            Assert.Equal(at.TotalSeconds, window.Moment!.Value.TotalSeconds, 0.011);
            Assert.Equal(at.TotalSeconds, window.PositionForTest.TotalSeconds, 0.011);
            // The part that was cut before is still there for a video.
            target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "mp4" });
            Assert.Equal((2.5, 9.0), (window.Edit.Start.TotalSeconds, window.Edit.End!.Value.TotalSeconds));
            Assert.Equal(["0:02.5", "0:09"], All(window).OfType<TextBox>().Where(box => AutomationProperties.GetName(box) is "Start" or "End").Select(box => box.Text));
            // Who is done while it plays gets what is seen then.
            target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "jpg" });
            var before = window.Moment.Value;
            window.PlayForTest();
            AppThread.WaitFor(() => window.PositionForTest > before + TimeSpan.FromSeconds(0.5));
            All(window).OfType<Button>().First(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(window.Moment > before + TimeSpan.FromSeconds(0.4));
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
    });

    [Fact]
    public void What_a_preset_brought_goes_with_its_format() => With("Files", window =>
    {
        try
        {
            Services.Preferences.Change(to => to.Presets = [new Services.Choices { Name = "For the shop", For = "picture", To = "avif", Way = "Smaller file", Side = "500" }]);
            var group = window.Groups.First(group => group.Kind == Kind.Picture);
            group.Rebuild();
            var preset = Choice(group, "Quality and size");
            preset.SelectedItem = preset.Items.OfType<ComboBoxItem>().First(item => item.Content as string == "For the shop");
            AppThread.Settle();
            Assert.Equal(500, group.Options().MaxPixels);
            AppThread.WaitFor(() => !group.IsGuessing);
            Assert.Contains(Texts(window), text => text.Contains(" · 500 × ", StringComparison.Ordinal));
            var target = Choice(group, "Convert to");
            target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "png" });
            AppThread.Settle();
            Assert.True(group.Options().KeepsSize);
        }
        finally
        {
            Services.Preferences.Change(to => to.Presets = []);
        }
    });

    [Fact]
    public void The_list_says_how_large_pictures_really_become_and_what_was_typed() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        group.OpenMore();
        var side = All(window).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Longest side, in pixels");
        // Nothing gets larger, so nothing says so.
        side.Text = "5000";
        AppThread.WaitFor(() => !group.IsGuessing);
        Assert.DoesNotContain(Texts(window), text => text.Contains("5000", StringComparison.Ordinal));
        side.Text = "300";
        AppThread.WaitFor(() => !group.IsGuessing);
        Assert.Contains(Texts(window), text => text.Contains(" · 300 × ", StringComparison.Ordinal));
        // A number counts more than the way that was chosen before, and the list says that too.
        group.Choose(Formats.Jpg);
        AppThread.Settle();
        All(window).OfType<TextBox>().First(box => AutomationProperties.GetName(box) == "Quality, 1 to 100").Text = "5";
        Assert.Equal("Own settings", (Choice(group, "Quality and size").SelectedItem as ComboBoxItem)!.Content);
        Assert.Equal(5, group.Options().ExactQuality);
        var ways = Choice(group, "Quality and size");
        ways.SelectedItem = ways.Items.OfType<ComboBoxItem>().First(item => item.Tag as string == "Best quality");
        AppThread.Settle();
        Assert.Null(group.Options().ExactQuality);
    });

    [Fact]
    public void A_photo_that_is_turned_is_not_called_the_same() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        foreach (var item in group.Items.Where(item => item.Source.Format != Formats.Jpg).ToList())
            group.Remove(item);
        group.Choose(Formats.Jpg);
        AppThread.Settle();
        Assert.Contains(Choice(group, "Quality and size").Items.OfType<ComboBoxItem>(), item => item.Tag as string == "Same quality");
        group.Items[0].Edit = new Edit { Turn = 90 };
        group.Rebuild();
        Assert.DoesNotContain(Choice(group, "Quality and size").Items.OfType<ComboBoxItem>(), item => item.Tag as string == "Same quality");
    });

    [Fact]
    public void Files_that_become_one_can_change_places() => With("Files", window =>
    {
        var group = window.Groups.First(group => group.Kind == Kind.Picture);
        var (first, second) = (group.Items[0], group.Items[1]);
        Assert.DoesNotContain(All(group.View).OfType<Button>(), button => AutomationProperties.GetName(button) == "Move down");
        var target = Choice(group, "Convert to");
        target.SelectedItem = target.Items.OfType<ComboBoxItem>().First(item => item.Tag is Format { Id: "pdf" });
        AppThread.Settle();
        Assert.Contains(Texts(window), text => text == "1.  " + first.Source.Name);
        All(group.View).OfType<Button>().First(button => AutomationProperties.GetName(button) == "Move down").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        AppThread.Settle();
        Assert.Equal([second, first], group.Items.Take(2));
        Assert.Contains(Texts(window), text => text == "2.  " + first.Source.Name);
        // The first one can't go further up.
        Assert.False(All(group.View).OfType<Button>().First(button => AutomationProperties.GetName(button) == "Move up").IsEnabled);
    });

    [Fact]
    public void A_moment_that_was_found_becomes_the_start_or_the_end() => AppThread.Run(() =>
    {
        Assert.SkipUnless(Ffmpeg.IsReady, "It needs FFmpeg.");
        AppThread.UseLook(mac: false, dark: false);
        var window = (EditWindow)Scenes.Open("Cut", AppThread.WaitFor);
        try
        {
            window.PlayForTest();
            AppThread.WaitFor(() => window.PositionForTest > TimeSpan.FromSeconds(3));
            window.PlayForTest();
            var at = window.PositionForTest;
            All(window).OfType<Button>().First(button => AutomationProperties.GetName(button) == "Start here").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(at.TotalSeconds, window.Edit.Start.TotalSeconds, 0.011);
            Assert.Equal(9, window.Edit.End!.Value.TotalSeconds, 0.001);
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
    });

    [Fact]
    public void A_video_plays_while_it_is_cut_and_moving_something_stops_it() => AppThread.Run(() =>
    {
        Assert.SkipUnless(Ffmpeg.IsReady, "It needs FFmpeg.");
        AppThread.UseLook(mac: false, dark: false);
        var window = (EditWindow)Scenes.Open("Cut", AppThread.WaitFor);
        try
        {
            window.PlayForTest();
            Assert.True(window.IsPlayingForTest);
            AppThread.WaitFor(() => window.PositionForTest > window.Edit.Start + TimeSpan.FromSeconds(0.4));
            window.PlayForTest();
            Assert.False(window.IsPlayingForTest);
            var at = window.PositionForTest;
            AppThread.Settle();
            Assert.Equal(at, window.PositionForTest);
            window.PlayForTest(); // goes on from there
            AppThread.WaitFor(() => window.PositionForTest > at);
            window.PlayForTest();
            // The size was being found out when it began to play. That goes on afterwards.
            window.PlayForTest();
            window.PlayForTest();
            AppThread.WaitFor(() => window.IsReadyForTest);
            Assert.Contains("→", window.SizeForTest, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
    });

    [Fact]
    public void A_frame_on_a_picture_moves_and_keeps_its_shape() => AppThread.Run(() =>
    {
        AppThread.UseLook(mac: false, dark: false);
        var window = (EditWindow)Scenes.Open("Crop", AppThread.WaitFor);
        try
        {
            var before = window.ViewForTest.Kept!.Value;
            window.ViewForTest.MoveForTest("Left", 0.1, 0);
            var after = window.ViewForTest.Kept!.Value;
            Assert.Equal(before.Right, after.Right, 0.001);
            Assert.True(after.Width < before.Width);
            Assert.Equal(before.Width / before.Height, after.Width / after.Height, 0.001);
            window.ViewForTest.MoveForTest("All", 5, 0); // no further than the edge
            Assert.Equal(1, window.ViewForTest.Kept!.Value.Right, 0.001);
            Assert.Equal(window.ViewForTest.Kept!.Value.X, window.Edit.Crop!.Left, 0.001);
        }
        finally
        {
            window.Close();
            AppThread.Settle();
        }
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
