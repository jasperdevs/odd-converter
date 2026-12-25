using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OddConverter.Engine;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Message = OddConverter.Engine.Message;
using ProgressBar = System.Windows.Controls.ProgressBar;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>The window: drop files, see what they become, convert.</summary>
internal sealed partial class MainWindow : Window
{
    private readonly List<FileGroup> _groups = [];
    private readonly Grid _layout = new();
    private readonly StackPanel _list = new() { Margin = new Thickness(Sizes.WindowEdge, 8, Sizes.WindowEdge, 8) };
    private readonly ContentControl _top = new() { Focusable = false }, _middle = new() { Focusable = false }, _bottom = new() { Focusable = false };
    private readonly Border _dropping = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly List<(string Path, Message Reason)> _leftOut = [];
    private bool _showsAllLeftOut, _isStopped, _removesLocation = Preferences.Current.RemoveLocation, _skipsExisting = Preferences.Current.SkipExisting;
    private int _presets = Preferences.Current.Presets.Count;
    private Task _work = Task.CompletedTask;
    private readonly Thumbnails _small;
    private readonly Queue<string> _found = [];
    private readonly CancellationTokenSource _closing = new();

    private bool _isAdding, _wasConverted;
    private CancellationTokenSource? _running;
    private Pause? _pause;
    private readonly Stopwatch _worked = new();
    private TimeLeft _left = new();
    private int _leftOf;
    private double _leftFrom, _leftHad;
    private List<FileItem> _batch = [];

    /// <summary>Files that came while others were converted. They are next.</summary>
    private readonly List<FileItem> _late = [];
    private (Part Part, double Done)? _gettingPart;
    private ProgressBar? _progress;
    private TextBlock? _status;
    private Button? _convert;

    /// <summary>What most people press next. It gets the focus when what had it is gone.</summary>
    private Button? _next;

    public MainWindow()
    {
        Title = "OddConverter";
        Width = 760;
        Height = 560;
        MinWidth = 640;
        MinHeight = 420;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition());
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_middle, 1);
        Grid.SetRow(_bottom, 2);
        Grid.SetRowSpan(_dropping, 3);
        _dropping.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush"); // all of it gets a shade lighter
        _layout.Children.Add(_top);
        _layout.Children.Add(_middle);
        _layout.Children.Add(_bottom);
        _layout.Children.Add(_dropping);
        Content = _layout;

        AllowDrop = true;
        DragEnter += (_, e) => Hover(e);
        DragOver += (_, e) => Hover(e);
        DragLeave += (_, _) => _dropping.Visibility = Visibility.Collapsed;
        Drop += Dropped;
        PreviewKeyDown += KeyPressed;
        Activated += (_, _) => FollowCommandLine();
        _refresh.Tick += (_, _) => ShowProgress();
        Preferences.Changed += PreferencesChanged;
        Theme.Changed += LookChanged;
        _small = new Thumbnails(() => _groups.SelectMany(group => group.Rows), () => IsRunning);
        Closed += (_, _) =>
        {
            _small.Dispose();
            Preferences.Changed -= PreferencesChanged;
            Theme.Changed -= LookChanged;
            _refresh.Stop();
            _groups.ForEach(group => group.Close());
            _closing.Cancel();
        };

        Show(null);
        Parts.Dress(this, _layout);
    }

    /// <summary>Everything again, in another language or size.</summary>
    public void Rebuild()
    {
        foreach (var group in _groups)
            group.Rebuild();
        Show(null);
        LocalizationService.ApplyTo(this);
        UiScale.ApplyToWindow(this, _layout, scaleWindowBounds: true);
    }

    /// <summary>A setting may have been changed in a terminal meanwhile.</summary>
    private void FollowCommandLine()
    {
        var (language, scale) = (Preferences.Current.Language, Preferences.Current.UiScale);
        if (IsRunning || !Preferences.ReadAgain() || (language, scale) == (Preferences.Current.Language, Preferences.Current.UiScale))
            return;
        LocalizationService.ApplyCurrentCulture(Preferences.Current.Language);
        UiScale.Set(Preferences.Current.UiScale);
        OddSnap.App.OpenAgain();
    }

    private bool IsRunning => _running is not null;

    private IEnumerable<FileItem> Items => _groups.SelectMany(group => group.Items);

    private void PreferencesChanged()
    {
        if (IsRunning)
        {
            // The rest follows once they are done, but a location that is out can't be taken back.
            if (Preferences.Current.RemoveLocation && !_removesLocation)
                _groups.ForEach(group => group.RemoveLocationsFromNow());
            return;
        }

        Follow(keepsDone: false);
    }

    /// <summary>Shows what was changed in the settings.</summary>
    private void Follow(bool keepsDone)
    {
        if (_removesLocation != Preferences.Current.RemoveLocation || _skipsExisting != Preferences.Current.SkipExisting || _presets != Preferences.Current.Presets.Count)
        {
            (_removesLocation, _skipsExisting, _presets) = (Preferences.Current.RemoveLocation, Preferences.Current.SkipExisting, Preferences.Current.Presets.Count);
            foreach (var group in _groups)
            {
                group.FollowLocation();
                group.Rebuild();
            }
        }

        foreach (var group in _groups)
            group.FollowNames(keepsDone);

        ShowBottom();
    }

    /// <summary>The logo is another picture on dark than on light.</summary>
    private void LookChanged()
    {
        if (_groups.Count == 0)
            Show(null);
    }

    // What the window shows

    private void Show(FileGroup? added)
    {
        bool isEmpty = _groups.Count == 0;
        if (isEmpty)
        {
            _wasConverted = false;
            _middle.Content = EmptyPage();
        }
        else
        {
            _list.Children.Clear();
            if (_leftOut.Count > 0)
                _list.Children.Add(LeftOut());
            foreach (var group in _groups)
                _list.Children.Add(group.View);
            if (_middle.Content is not ScrollViewer { Content: StackPanel shown } || shown != _list)
            {
                if (_list.Parent is ScrollViewer old)
                    old.Content = null;
                var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _list };
                _middle.Content = scroll;
                _small.Follow(scroll);
            }

            added?.View.BringIntoView();
        }

        ShowBottom();
    }

    /// <summary>What to do first, a bit above the middle and with nothing around it.</summary>
    private Grid EmptyPage()
    {
        var title = Parts.Words(Parts.T("Drop files or folders here"), Sizes.Subtitle);
        title.FontWeight = FontWeights.SemiBold;
        title.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var about = Parts.Words(Parts.T("Pictures, videos, sound, documents, tables, and subtitles."), quiet: true);
        about.TextAlignment = TextAlignment.Center;
        about.Margin = new Thickness(0, 4, 0, 16);
        about.MaxWidth = 360;
        var files = WindowParts.Answer("Choose files", ChooseFiles, does: true);
        files.HorizontalAlignment = HorizontalAlignment.Center;
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 440, Margin = new Thickness(0, 0, 0, 24), Children = { title, about, files } };

        var page = new Grid { Margin = new Thickness(Sizes.WindowEdge, 8, Sizes.WindowEdge, 0) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(middle, 1);
        page.Children.Add(middle);
        if (_leftOut.Count > 0)
            page.Children.Add(LeftOut());
        return page;
    }

    /// <summary>Files that can't be converted, and why. A few by name, many as a number.</summary>
    private Border LeftOut()
    {
        const int atFirst = 3;
        var words = new StackPanel { Margin = new Thickness(12, 4, 12, 4) };
        if (_leftOut.Count > 1)
            words.Children.Add(Parts.Words(Parts.T("{0} files were left out.", _leftOut.Count)));
        foreach (var (path, reason) in _leftOut.Take(_showsAllLeftOut ? 500 : atFirst))
            words.Children.Add(Parts.Words($"{Path.GetFileName(path)}: {Parts.T(reason)}", quiet: _leftOut.Count > 1));
        if (_leftOut.Count > atFirst && !_showsAllLeftOut)
        {
            var rest = WindowParts.Answer(Parts.T("Show more ({0})", (_leftOut.Count - atFirst).ToString("N0", CultureInfo.CurrentCulture)), () => { _showsAllLeftOut = true; Show(null); });
            rest.Margin = new Thickness(0, 8, 0, 4);
            rest.HorizontalAlignment = HorizontalAlignment.Left;
            words.Children.Add(rest);
        }

        Parts.Announce((TextBlock)words.Children[0]);
        var close = Parts.IconButton('\uE711', "Close", () => { ForgetLeftOut(); Show(null); });
        var icon = Parts.Glyph('\uE7BA', brush: "SystemFillColorCautionBrush");
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        var card = Parts.Card(new DockPanel { Children = { icon, close, words } }, new Thickness(16, 6, 8, 6));
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    private void ForgetLeftOut()
    {
        _leftOut.Clear();
        _showsAllLeftOut = false;
    }

    private void ShowBottom()
    {
        int before = 0, all = Items.Count();
        foreach (var group in _groups)
        {
            group.FollowPlace(before, all);
            before += group.Items.Count;
        }

        bool hadFocus = _bottom.IsKeyboardFocusWithin || _top.IsKeyboardFocusWithin;
        _progress = null;
        _status = null;
        _convert = _next = null;
        StackPanel? tools = WindowParts.Row(4, IsRunning ? [] : Tools());
        PutToolsOnTop(ref tools);
        _bottom.Content = IsRunning ? RunningBottom() : _groups.Count == 0 ? EmptyBottom(tools) : IsAllDone ? DoneBottom(tools) : ReadyBottom(tools);
        if (hadFocus)
            Parts.FocusSoon(() => _next, _bottom);
    }

    private bool IsAllDone => _wasConverted && !Items.Any(item => item.State == State.Waiting);

    private UIElement[] Tools()
    {
        var (settings, folder) = (Parts.IconButton('\uE713', "Settings", OpenSettings), Parts.IconButton('\uE8F4', "Add folder", ChooseFolder));
        if (_groups.Count > 0 && IsAllDone)
            return [settings, Parts.IconButton('\uE710', "Add files", ChooseFiles)];
        return _groups.Count == 0 ? [settings, folder] : [settings, Parts.IconButton('\uE710', "Add files", ChooseFiles, showText: true), folder, CopyButton(), Parts.IconButton('\uE711', "Empty the list", StartOver)];
    }

    /// <summary>On a Mac they are in the title bar. Then there are none left for the bottom.</summary>
    partial void PutToolsOnTop(ref StackPanel? tools);

    private static Border Bottom(UIElement? left, UIElement? right)
    {
        var line = new DockPanel { MinHeight = Sizes.ControlHeight };
        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
        }

        line.Children.Add(left ?? new Border()); // the last one fills what is left
        return new Border { Padding = new Thickness(Sizes.WindowEdge, 12, Sizes.WindowEdge, 20), Child = line };
    }

    private Border EmptyBottom(StackPanel? tools)
    {
        if (tools is null && !_isAdding)
            return new Border { Height = Sizes.WindowEdge };
        _status = Parts.Words(_isAdding ? Parts.T("Looking for files...") : "", quiet: true);
        return Bottom(tools is null ? _status : WindowParts.Row(8, tools, _status), null);
    }

    private Border ReadyBottom(StackPanel? tools)
    {
        string? folder = Preferences.Current.Folder;
        var places = new List<(string, string, string?)> { (Parts.T("Beside the originals"), "", null) };
        foreach (var known in new[] { folder, Preferences.Current.LastFolder }.OfType<string>().Distinct())
            places.Add((Path.GetFileName(known.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : known, known, known));
        places.Add((Parts.T("Choose folder..."), "?", null));
        var place = Parts.Choice("Where to save", places, folder ?? "", ChoosePlace, 176);
        place.MaxWidth = 220;
        place.ToolTip = Parts.T("Where to save");

        _convert = WindowParts.Answer("Convert", () => _ = ConvertAsync(), does: true);
        _convert.IsDefault = true;
        _next = _convert;
        _convert.IsEnabled = !_isAdding && _groups.TrueForAll(group => group.IsReady);
        if (tools is not null)
            tools.HorizontalAlignment = HorizontalAlignment.Left;
        return Bottom(tools, WindowParts.Row(8, place, _convert));
    }

    /// <summary>What was chosen here, as a command for a script.</summary>
    private Button CopyButton()
    {
        Button button = null!;
        return button = Parts.IconButton('\uE8C8', "Copy as command", async () =>
        {
            string text = string.Join(Environment.NewLine, _groups.Where(group => group.IsReady).SelectMany(group => group.AsCommands()));
            if (!await Copier.TryCopyAsync(text))
                return;
            button.Content = Parts.Glyph('\uE73E');
            button.ToolTip = Parts.T("Copied");
            AutomationProperties.SetName(button, Parts.T("Copied"));
            await Task.Delay(1500);
            button.Content = Parts.Glyph('\uE8C8');
            button.ToolTip = Parts.T("Copy as command");
            AutomationProperties.SetName(button, Parts.T("Copy as command"));
        });
    }

    private Border RunningBottom()
    {
        _status = Parts.Words("", Sizes.SmallText, quiet: true, wraps: false);
        _status.Margin = new Thickness(0, 6, 0, 0);
        _progress = new ProgressBar { Height = 4, Maximum = 1 };
        AutomationProperties.SetName(_progress, Parts.T("Progress"));
        var cancel = WindowParts.Answer("Cancel", () =>
        {
            _pause?.Set(false);
            _running?.Cancel();
        });
        Button pause = null!;
        pause = WindowParts.Answer(_pause is { IsOn: true } ? "Resume" : "Pause", () =>
        {
            if (_pause is null)
                return;
            _pause.Set(!_pause.IsOn);
            if (_pause.IsOn)
                _worked.Stop();
            else
                _worked.Start();
            pause.Content = Parts.T(_pause.IsOn ? "Resume" : "Pause");
            ShowProgress();
        });
        _next = cancel;
        var answers = WindowParts.Row(8, pause, cancel);
        answers.Margin = new Thickness(16, 0, 0, 0);
        return Bottom(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _progress, _status } }, answers);
    }

    private Border DoneBottom(StackPanel? tools)
    {
        _status = Parts.Words(Summary());
        Parts.Announce(_status);
        _status.Margin = new Thickness(tools is null ? 0 : 8, 0, 16, 0);
        var answers = new List<UIElement>();
        bool anyFailed = Items.Any(item => item.State is State.Failed or State.Stopped);
        bool anyDone = Items.Any(item => item.State == State.Done);
        if (anyFailed)
            answers.Add(WindowParts.Answer("Try again", TryAgain, does: !anyDone));
        answers.Add(WindowParts.Answer("Start over", StartOver, does: !anyDone && !anyFailed));
        if (anyDone)
            answers.Add(WindowParts.Answer("Show in folder", ShowResults, does: true));
        _next = answers[^1] as Button;
        if (tools is null)
            return Bottom(_status, WindowParts.Row(8, WindowParts.InOrder([.. answers])));
        DockPanel.SetDock(tools, Dock.Left);
        return Bottom(new DockPanel { Children = { tools, _status } }, WindowParts.Row(8, WindowParts.InOrder([.. answers])));
    }

    private string Summary()
    {
        int done = Items.Count(item => item.State == State.Done), failed = Items.Count(item => item.State == State.Failed), stopped = Items.Count(item => item.State == State.Stopped), left = Items.Count(item => item.State == State.Skipped);
        var parts = new List<string>();
        if (done > 0)
            parts.Add(done > 1 && Items.Where(item => item.State == State.Done).All(item => item.Job!.IsPart) && Items.Where(item => item.State == State.Done).Select(item => item.Job!.Files[0]).Distinct().Count() == 1 ? Parts.T("{0} files became one", done) : Parts.T("{0} converted", done));
        if (left > 0)
            parts.Add(Parts.T("{0} unchanged", left));
        if (failed > 0)
            parts.Add(Parts.T("{0} not converted", failed));
        if (stopped > 0)
            parts.Add(Parts.T("{0} stopped", stopped));
        // Only when all of them can be compared: sound is always smaller than the video it was in. What many became
        // together counts once.
        var results = Items.Where(item => item.State == State.Done).ToList();
        bool compares = results.TrueForAll(item => item.Job is { Files.Count: 1, ResultSize: > 0, Target: var target } && (target.Kind == item.Source.Format.Kind || target.Kind == Kind.Video && item.Source.IsAnimated || target == Formats.Gif));
        long saved = !compares ? 0 : results.GroupBy(item => item.Job!.Files[0]).Sum(same => same.Sum(item => item.Source.Size) - same.First().Job!.ResultSize);
        if (Math.Abs(saved) >= 1000)
            parts.Add(Parts.T(saved > 0 ? "{0} smaller" : "{0} larger", ByteSize.Show(Math.Abs(saved))));
        return string.Join(LocalizationService.CurrentLanguageCode is "ar" ? "، " : ", ", parts);
    }

    // Adding files

    /// <param name="isMore">They belong to what was added just before, like the files of the right-click menu, which come one by one.</param>
    public void Add(IEnumerable<string> paths, bool isMore = false)
    {
        if (!isMore && !_isAdding)
            ForgetLeftOut();
        foreach (var path in paths)
            _found.Enqueue(path);
        if (!_isAdding && _found.Count > 0)
            _ = AddAsync();
    }

    private async Task AddAsync()
    {
        _isAdding = true;
        ShowBottomUnlessRunning();
        FileGroup? added = null;
        try
        {
            while (_found.Count > 0)
            {
                string[] paths = [.. _found];
                _found.Clear();
                List<(string, Message)> left = [], others = [];
                var sources = await Task.Run(() => Source.Find(paths, (path, reason) => left.Add((path, reason)), stop: _closing.Token, others: (folder, names) => others.Add((folder, new("{0} files in it were left out: {1}", names.Count, string.Join(", ", names.Take(3)) + (names.Count > 3 ? ", ..." : ""))))).ToList());
                if (sources.Count > 0)
                    left.AddRange(others);
                _leftOut.AddRange(left);
                var known = Items.Select(item => item.Source.Path).ToHashSet(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
                if (sources.Count > 0 && sources.TrueForAll(source => known.Contains(source.Path)))
                    _leftOut.Add((sources[0].Path, "It is in the list already."));
                foreach (var same in sources.Where(source => !known.Contains(source.Path)).GroupBy(FileGroup.KeyOf))
                {
                    var items = same.Select(source => new FileItem(source)).ToList();
                    if (_groups.Find(group => group.Key == same.Key) is { } group)
                    {
                        group.Add(items);
                    }
                    else
                    {
                        group = new FileGroup(items[0]);
                        if (items.Count > 1)
                            group.Add(items.Skip(1));
                        group.Changed += GroupChanged;
                        group.RowsChanged += _small.Soon;
                        group.Emptied += GroupEmptied;
                        _groups.Add(group);
                    }

                    // What is dropped onto a list that is being converted belongs to it.
                    if (IsRunning && group.IsLocked && !group.BecomesOne)
                    {
                        foreach (var item in items)
                            item.Job = group.JobFor(item, group.Items.IndexOf(item) + 1, group.Items.Count);
                        _late.AddRange(items);
                        _batch.AddRange(items);
                        group.Lock(true); // now each of them can be stopped too
                    }
                    else if (IsRunning)
                    {
                        group.IsNext = true;
                    }

                    added = group;
                }

                if (sources.Count == 0 && left.Count == 0)
                    _leftOut.Add((paths[0], "There is nothing in there that OddConverter can convert."));
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Error("add", ex);
            _leftOut.Add((Path.GetFileName(_found.FirstOrDefault() ?? ""), Problems.Explain(ex)));
        }
        finally
        {
            _isAdding = false;
        }

        Show(added);
    }

    private void ShowBottomUnlessRunning()
    {
        if (!IsRunning)
            ShowBottom();
    }

    private void GroupChanged()
    {
        if (_convert is null || IsAllDone)
            ShowBottomUnlessRunning();
        else
            _convert.IsEnabled = !_isAdding && _groups.TrueForAll(group => group.IsReady);
    }

    private void GroupEmptied(FileGroup group)
    {
        group.Close();
        _groups.Remove(group);
        Show(null);
    }

    private void Hover(DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        _dropping.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Dropped(object sender, DragEventArgs e)
    {
        _dropping.Visibility = Visibility.Collapsed;
        e.Handled = true;
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths)
            Add(paths);
    }

    private void KeyPressed(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.O && Keyboard.Modifiers.HasFlag(OperatingSystem.IsMacOS() ? ModifierKeys.Windows : ModifierKeys.Control))
        {
            e.Handled = true;
            ChooseFiles();
        }
    }

    private void ChooseFiles()
    {
        string all = string.Join(';', Formats.All.Where(format => format != Formats.Text && format != Formats.Html).SelectMany(format => format.Extensions).Select(extension => "*." + extension));
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Parts.T("Choose files"), Filter = $"{Parts.T("Files OddConverter can convert")}|{all}|{Parts.T("All files")}|*.*" };
        if (dialog.ShowDialog(this) == true)
            Add(dialog.FileNames);
    }

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Parts.T("Choose folder") };
        if (dialog.ShowDialog(this) == true)
            Add([dialog.FolderName]);
    }

    private void ChoosePlace(string place)
    {
        if (place == "?")
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Parts.T("Where to save") };
            if (dialog.ShowDialog(this) == true)
                Preferences.Change(preferences => preferences.Folder = preferences.LastFolder = dialog.FolderName);
            else
                Dispatcher.BeginInvoke(ShowBottomUnlessRunning); // the list still shows "Choose folder..."
            return;
        }

        Preferences.Change(preferences => preferences.Folder = place.Length == 0 ? null : place);
    }

    private void OpenSettings()
    {
        var open = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault();
        if (open is null)
            new SettingsWindow { Owner = this }.Show();
        else
            open.Activate();
    }

    // Converting

    private async Task ConvertAsync()
    {
        if (IsRunning || _isAdding || _groups.Count == 0 || !_groups.TrueForAll(group => group.IsReady))
            return;
        _batch = [];
        _late.Clear();
        int number = 0, all = Items.Count();
        foreach (var group in _groups)
        {
            // One file of all of them is made again with all of them.
            bool isAgain = group.BecomesOne && group.Items.Exists(item => item.State is State.Waiting or State.Stopped);
            foreach (var item in group.Items)
            {
                number++;
                if (!isAgain && item.State is not (State.Waiting or State.Stopped))
                    continue;
                item.Job = group.JobFor(item, number, all);
                _batch.Add(item);
            }
        }

        if (_batch.Count == 0)
            return;
        foreach (var group in _groups)
            group.Lock(true);
        using var running = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        using var pause = new Pause();
        (_running, _pause, _gettingPart, _leftOf) = (running, pause, null, 0);
        _worked.Restart();
        ShowBottom();
        _refresh.Start();
        ShowProgress();
        using (StayAwake.While())
        {
            var jobs = _batch.Select(item => item.Job!).ToList();
            while (jobs.Count > 0)
            {
                try
                {
                    var now = jobs;
                    await (_work = Task.Run(() => Conversion.RunAsync(now, null, (part, done) => _gettingPart = (part, done), running.Token, pause)));
                }
                catch (Exception ex)
                {
                    Log.Error("convert", ex);
                }

                jobs = running.IsCancellationRequested ? [] : [.. _late.Select(item => item.Job!)];
                _late.Clear();
            }
        }

        _refresh.Stop();
        _worked.Stop();
        (_running, _pause) = (null, null);
        _small.Soon();
        ShowOnTaskbarButton(null);
        foreach (var job in _batch.Select(item => item.Job!).Where(job => job.Problem is not null))
            Log.Warning("convert", $"{job.Source.Format} to {job.Target}: {job.Message}", job.Problem);
        if (_closing.IsCancellationRequested)
            return;
        _wasConverted = true;
        Follow(keepsDone: true);
        FileGroup? failed = null;
        foreach (var group in _groups)
        {
            group.Lock(false);
            group.IsNext = false;
            group.Update();
            if (group.ShowFailedFirst())
                failed ??= group;
        }

        // Among many lists, nobody should have to look for it.
        failed?.View.BringIntoView();

        ShowBottom();
        if (!running.IsCancellationRequested)
            Finished();
    }

    private void Finished()
    {
        TellFinished();
        bool anyDone = _batch.Exists(item => item.State == State.Done);
        if (Preferences.Current.OpenFolderWhenDone && anyDone)
            ShowResults();
        else if (Preferences.Current.ShowMessageWhenDone && anyDone && !IsActive)
            DoneMessage.Show(Summary(), ShowResults);
    }

    private void ShowProgress()
    {
        double seconds = _worked.Elapsed.TotalSeconds;
        foreach (var group in _groups)
            group.Update(seconds);
        if (_progress is null || _status is null || _batch.Count == 0)
            return;
        if (_gettingPart is ({ } part, < 1 and var got))
        {
            (_leftOf, _leftFrom, _leftHad) = (0, 0, 0);
            _worked.Restart(); // it says nothing about how fast files are converted
            _progress.Value = got;
            _status.Text = Parts.T(part == Ffmpeg.Part ? "Getting the part for video and sound, only this once: {0} of {1} MB" : "Getting the part for documents, only this once: {0} of {1} MB", (int)(got * part.Megabytes), part.Megabytes);
            return;
        }

        // By how much work each is: one long video takes longer than a hundred photos.
        var counted = _batch.Where(item => item is { Job: not null, State: not State.Stopped }).ToList();
        double done = counted.Count == 0 ? 0 : counted.Sum(item => item.Job!.Weight * (item.State is State.Waiting ? 0 : item.State is State.Working ? item.Job.Progress : 1)) / counted.Sum(item => item.Job!.Weight);
        int finished = _batch.Count(item => item.State is State.Done or State.Failed or State.Skipped);
        _progress.Value = done;
        // Once some are stopped or more came, all that was known about the speed is for something else.
        if (counted.Count != _leftOf)
            (_left, _leftOf, _leftFrom, _leftHad) = (new TimeLeft(), counted.Count, seconds, Math.Min(done, 0.999));
        var left = _left.Add(seconds - _leftFrom, (done - _leftHad) / (1 - _leftHad));
        // All of them can't be done before one of them is.
        if (left is not null && _groups.Max(group => group.LongestLeft) is { } one && one > left)
            left = one;
        string count = Parts.T("{0} of {1}", finished, counted.Count);
        _status.Text = _running is { IsCancellationRequested: true } ? Parts.T("Stopping...") : _pause is { IsOn: true } ? $"{count} · {Parts.T("Paused")}" : left is { } time ? $"{count} · {Parts.T(TimeLeft.Say(time))}" : count;
        ShowOnTaskbarButton(done);
    }

    private void TryAgain()
    {
        foreach (var item in Items.Where(item => item.State is State.Failed or State.Stopped))
            item.Job = null;
        _ = ConvertAsync();
    }

    private void StartOver()
    {
        _groups.ForEach(group => group.Close());
        _groups.Clear();
        ForgetLeftOut();
        Show(null);
    }

    private void ShowResults()
    {
        if ((_batch.Find(item => item.Job is { State: State.Done, Files.Count: > 0 }) ?? Items.FirstOrDefault(item => item.Job is { State: State.Done, Files.Count: > 0 })) is { } first)
            Opener.Show(first.Job!.Files[0]);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (IsRunning && !_isStopped)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(async () =>
            {
                if (await StopAsync(this))
                    Close();
            });
        }

        base.OnClosing(e);
    }

    /// <summary>Asks whether to stop when something is being converted, and then waits until nothing half finished is left.</summary>
    /// <returns>Whether OddConverter may end now.</returns>
    public async Task<bool> StopAsync(Window asking)
    {
        if (IsRunning && !_isStopped)
        {
            if (!ThemedConfirmDialog.Confirm(asking, "Stop converting?", "Files that are done stay. The others are not converted.", "Stop", "Keep going"))
                return false;
            _running?.Cancel();
            await Task.WhenAny(_work, Task.Delay(TimeSpan.FromSeconds(10)));
        }

        return _isStopped = true;
    }

    /// <summary>How far it is, in the button of the taskbar.</summary>
    partial void ShowOnTaskbarButton(double? progress);

    /// <summary>Someone who does something else meanwhile sees that it is done.</summary>
    partial void TellFinished();

    // For tests and pictures

    /// <summary>As if it was converting, and this far.</summary>
    internal void ShowForTest(double[] progress)
    {
        _running = new CancellationTokenSource();
        _batch = [.. Items];
        foreach (var (item, done) in _batch.Zip(progress))
            (item.Job = new Job(item.Source, _groups[0].Target, new Options())).Pretend(done);
        foreach (var group in _groups)
            group.Lock(true);
        ShowBottom();
        ShowProgress();
        _running = null;
        _small.Soon();
    }

    internal Task ConvertForTest() => ConvertAsync();
    internal bool IsBusy => _isAdding || IsRunning;
    internal IReadOnlyList<FileGroup> Groups => _groups;
}
