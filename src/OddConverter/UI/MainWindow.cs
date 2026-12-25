using System.ComponentModel;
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
    private readonly ContentControl _middle = new() { Focusable = false }, _bottom = new() { Focusable = false };
    private readonly Border _dropping = new() { BorderThickness = new Thickness(2), Margin = new Thickness(8), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly List<(string Path, Message Reason)> _leftOut = [];
    private readonly Queue<string> _found = [];
    private readonly CancellationTokenSource _closing = new();

    private bool _isAdding, _wasConverted;
    private CancellationTokenSource? _running;
    private List<FileItem> _batch = [];
    private double? _gettingFfmpeg;
    private ProgressBar? _progress;
    private TextBlock? _status;
    private Button? _convert;

    public MainWindow()
    {
        Title = "OddConverter";
        Width = 760;
        Height = 560;
        MinWidth = 600;
        MinHeight = 420;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _layout.RowDefinitions.Add(new RowDefinition());
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_bottom, 1);
        Grid.SetRowSpan(_dropping, 2);
        _dropping.SetResourceReference(Border.CornerRadiusProperty, "ControlCornerRadius");
        _dropping.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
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
        _refresh.Tick += (_, _) => ShowProgress();
        Preferences.Changed += PreferencesChanged;
        Closed += (_, _) =>
        {
            Preferences.Changed -= PreferencesChanged;
            _refresh.Stop();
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

    private bool IsRunning => _running is not null;

    private IEnumerable<FileItem> Items => _groups.SelectMany(group => group.Items);

    private void PreferencesChanged()
    {
        if (!IsRunning)
            ShowBottom();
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
                _middle.Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = _list };
            }

            added?.View.BringIntoView();
        }

        ShowBottom();
    }

    private Grid EmptyPage()
    {
        var title = Parts.Words(Parts.T("Drop files or folders here"), Sizes.Subtitle);
        title.FontWeight = FontWeights.SemiBold;
        title.TextAlignment = TextAlignment.Center;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var about = Parts.Words(Parts.T("Pictures, videos, sound, PDFs, tables and subtitles. Everything stays on your computer."), quiet: true);
        about.TextAlignment = TextAlignment.Center;
        about.Margin = new Thickness(0, 8, 0, 20);
        var files = WindowParts.Answer("Choose files", ChooseFiles, does: true);
        var buttons = WindowParts.Row(8, WindowParts.InOrder(WindowParts.Answer("Choose folder", ChooseFolder), files));
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        var logo = new Image { Source = Parts.Logo, Width = 56, Height = 56, Margin = new Thickness(0, 0, 0, 16), HorizontalAlignment = HorizontalAlignment.Center };
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 440, Children = { logo, title, about, buttons } };

        var page = new Grid { Margin = new Thickness(Sizes.WindowEdge, 8, Sizes.WindowEdge, 0) };
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition());
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var place = Parts.Card(middle, new Thickness(24));
        Grid.SetRow(place, 1);
        page.Children.Add(place);
        if (_leftOut.Count > 0)
            page.Children.Add(LeftOut());
        if (!Preferences.Current.AskedAboutFileMenu)
        {
            place.Margin = new Thickness(0, 0, 0, 12);
            var question = MenuQuestion();
            Grid.SetRow(question, 2);
            page.Children.Add(question);
        }

        return page;
    }

    /// <summary>The only thing OddConverter asks, once, and in a place where it can be ignored.</summary>
    private Border MenuQuestion()
    {
        var answers = WindowParts.Row(8, WindowParts.InOrder(WindowParts.Answer("No thanks", () => Answer(false)), WindowParts.Answer("Turn on", () => Answer(true))));
        return Parts.Setting('\uE962', "Convert from the right-click menu too", FileMenu.Note, answers);

        void Answer(bool on)
        {
            if (on)
                FileMenu.TrySet(true);
            Preferences.Change(preferences => preferences.AskedAboutFileMenu = true);
            Show(null);
        }
    }

    /// <summary>Files that can't be converted, and why. A few by name, many as a number.</summary>
    private Border LeftOut()
    {
        string text = _leftOut.Count == 1
            ? $"{Path.GetFileName(_leftOut[0].Path)}: {Parts.T(_leftOut[0].Reason)}"
            : Parts.T("{0} files were left out. OddConverter can't convert them.", _leftOut.Count);
        var words = Parts.Words(text);
        words.Margin = new Thickness(12, 4, 12, 4);
        words.ToolTip = string.Join('\n', _leftOut.Take(20).Select(left => $"{Path.GetFileName(left.Path)}: {Parts.T(left.Reason)}")) + (_leftOut.Count > 20 ? "\n…" : "");
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var close = Parts.IconButton('\uE711', "Close", () => { _leftOut.Clear(); Show(null); });
        var icon = Parts.Glyph('\uE7BA', brush: "SystemFillColorCautionBrush");
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        var card = Parts.Card(new DockPanel { Children = { icon, close, words } }, new Thickness(16, 6, 8, 6));
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    private void ShowBottom()
    {
        _progress = null;
        _status = null;
        _convert = null;
        _bottom.Content = IsRunning ? RunningBottom() : _groups.Count == 0 ? EmptyBottom() : _wasConverted && !Items.Any(item => item.State == State.Waiting) ? DoneBottom() : ReadyBottom();
    }

    private static Button SettingsButton(Action open) => Parts.IconButton('\uE713', "Settings", open);

    private Border Bottom(UIElement left, UIElement? right)
    {
        var line = new DockPanel { MinHeight = Sizes.ControlHeight };
        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            line.Children.Add(right);
        }

        line.Children.Add(left);
        return new Border { Padding = new Thickness(Sizes.WindowEdge, 12, Sizes.WindowEdge, 20), Child = line };
    }

    private Border EmptyBottom()
    {
        _status = Parts.Words(_isAdding ? Parts.T("Looking for files...") : "", quiet: true);
        return Bottom(WindowParts.Row(8, SettingsButton(OpenSettings), _status), null);
    }

    private Border ReadyBottom()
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
        _convert.IsEnabled = !_isAdding && _groups.TrueForAll(group => group.IsReady);
        var tools = WindowParts.Row(4, SettingsButton(OpenSettings), Parts.IconButton('\uE710', "Add files", ChooseFiles, showText: true), Parts.IconButton('\uE8F4', "Add folder", ChooseFolder));
        tools.HorizontalAlignment = HorizontalAlignment.Left;
        return Bottom(tools, WindowParts.Row(8, place, _convert));
    }

    private Border RunningBottom()
    {
        _status = Parts.Words("", Sizes.SmallText, quiet: true, wraps: false);
        _status.Margin = new Thickness(0, 6, 0, 0);
        _progress = new ProgressBar { Height = 4, Maximum = 1 };
        AutomationProperties.SetName(_progress, Parts.T("Progress"));
        var cancel = WindowParts.Answer("Cancel", () => { _running?.Cancel(); }, cancels: true);
        cancel.Margin = new Thickness(16, 0, 0, 0);
        return Bottom(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _progress, _status } }, cancel);
    }

    private Border DoneBottom()
    {
        _status = Parts.Words(Summary());
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _status.Margin = new Thickness(0, 0, 16, 0);
        var answers = new List<UIElement>();
        bool anyFailed = Items.Any(item => item.State is State.Failed or State.Stopped);
        bool anyDone = Items.Any(item => item.State == State.Done);
        if (anyFailed)
            answers.Add(WindowParts.Answer("Try again", TryAgain, does: !anyDone));
        answers.Add(WindowParts.Answer("Start over", StartOver, does: !anyDone && !anyFailed));
        if (anyDone)
            answers.Add(WindowParts.Answer("Show in folder", ShowResults, does: true));
        return Bottom(_status, WindowParts.Row(8, WindowParts.InOrder([.. answers])));
    }

    private string Summary()
    {
        int done = Items.Count(item => item.State == State.Done), failed = Items.Count(item => item.State == State.Failed), stopped = Items.Count(item => item.State == State.Stopped), left = Items.Count(item => item.State == State.Skipped);
        var parts = new List<string>();
        if (done > 0)
            parts.Add(Parts.T("{0} converted", done));
        if (left > 0)
            parts.Add(Parts.T("{0} unchanged", left));
        if (failed > 0)
            parts.Add(Parts.T("{0} failed", failed));
        if (stopped > 0)
            parts.Add(Parts.T("{0} stopped", stopped));
        // Only between things that can be compared: sound is always smaller than the video it was in.
        var same = Items.Where(item => item is { State: State.Done, Job.Files.Count: 1 } && item.Job.Target.Kind == item.Source.Format.Kind && item.Job.ResultSize > 0).ToList();
        long saved = same.Sum(item => item.Source.Size - item.Job!.ResultSize);
        if (saved >= 1000)
            parts.Add(Parts.T("{0} smaller", ByteSize.Show(saved)));
        return string.Join(LocalizationService.CurrentLanguageCode is "ar" ? "، " : ", ", parts);
    }

    // Adding files

    public void Add(IEnumerable<string> paths)
    {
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
        _leftOut.Clear();
        try
        {
            while (_found.Count > 0)
            {
                string[] paths = [.. _found];
                _found.Clear();
                var left = new List<(string, Message)>();
                var sources = await Task.Run(() => Source.Find(paths, (path, reason) => left.Add((path, reason)), stop: _closing.Token).ToList());
                _leftOut.AddRange(left);
                var known = Items.Select(item => item.Source.Path).ToHashSet(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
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
                        group.Emptied += GroupEmptied;
                        if (IsRunning)
                            group.Lock(true);
                        _groups.Add(group);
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
        if (_convert is null)
            ShowBottomUnlessRunning();
        else
            _convert.IsEnabled = !_isAdding && _groups.TrueForAll(group => group.IsReady);
    }

    private void GroupEmptied(FileGroup group)
    {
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
        foreach (var group in _groups)
        {
            var options = group.Options();
            foreach (var item in group.Items.Where(item => item.State is State.Waiting or State.Stopped))
            {
                item.Job = new Job(item.Source, group.Target, options);
                _batch.Add(item);
            }

            group.Lock(true);
        }

        if (_batch.Count == 0)
            return;
        using var running = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _running = running;
        _gettingFfmpeg = null;
        ShowBottom();
        _refresh.Start();
        ShowProgress();
        using (StayAwake.While())
        {
            var jobs = _batch.Select(item => item.Job!).ToList();
            try
            {
                await Task.Run(() => Conversion.RunAsync(jobs, null, done => _gettingFfmpeg = done, running.Token));
            }
            catch (Exception ex)
            {
                Log.Error("convert", ex);
            }
        }

        _refresh.Stop();
        _running = null;
        ShowOnTaskbarButton(null);
        foreach (var job in _batch.Select(item => item.Job!).Where(job => job.Problem is not null))
            Log.Warning("convert", $"{job.Source.Format} to {job.Target}: {job.Message}", job.Problem);
        if (_closing.IsCancellationRequested)
            return;
        _wasConverted = true;
        foreach (var group in _groups)
        {
            group.Lock(false);
            group.Update();
            group.ShowFailedFirst();
        }

        ShowBottom();
        if (!running.IsCancellationRequested)
            Finished();
    }

    private void Finished()
    {
        TellFinished();
        if (Preferences.Current.OpenFolderWhenDone && _batch.Exists(item => item.State == State.Done))
            ShowResults();
    }

    private void ShowProgress()
    {
        foreach (var group in _groups)
            group.Update();
        if (_progress is null || _status is null || _batch.Count == 0)
            return;
        if (_gettingFfmpeg is < 1 and var got && !Ffmpeg.IsReady)
        {
            _progress.Value = got;
            _status.Text = Parts.T("Getting the part for video and sound, only this once: {0} of {1} MB", (int)(got * Ffmpeg.DownloadMegabytes), Ffmpeg.DownloadMegabytes);
            return;
        }

        double done = _batch.Average(item => item.State is State.Waiting ? 0 : item.State is State.Working ? item.Job!.Progress : 1);
        int finished = _batch.Count(item => item.State is not (State.Waiting or State.Working));
        _progress.Value = done;
        _status.Text = _running is { IsCancellationRequested: true } ? Parts.T("Stopping...") : Parts.T("{0} of {1}", finished, _batch.Count);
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
        _groups.Clear();
        _leftOut.Clear();
        Show(null);
    }

    private void ShowResults()
    {
        if ((_batch.Find(item => item.Job is { State: State.Done, Files.Count: > 0 }) ?? Items.FirstOrDefault(item => item.Job is { State: State.Done, Files.Count: > 0 })) is { } first)
            Opener.Show(first.Job!.Files[0]);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (IsRunning && !ThemedConfirmDialog.Confirm(this, "Stop converting?", "Files that are done stay. The others are not converted.", "Stop", "Keep going"))
            e.Cancel = true;
        base.OnClosing(e);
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
    }

    internal Task ConvertForTest() => ConvertAsync();
    internal bool IsBusy => _isAdding || IsRunning;
    internal IReadOnlyList<FileGroup> Groups => _groups;
}
