using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OddConverter.Engine;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace OddConverter.UI;

/// <summary>
/// One file by itself: what it looks like, what it becomes and how large that will be, and what to change about it before.
/// </summary>
internal sealed class EditWindow : Window
{
    /// <summary>As much as a window shows. To compare them, every pixel can matter.</summary>
    private int Pixels => _isComparing ? 5000 : 1600;
    private static readonly (string Name, string? Shape)[] Shapes = [("Whole picture", null), ("Free", "free"), ("1:1", "1:1"), ("4:3", "4:3"), ("3:2", "3:2"), ("16:9", "16:9"), ("9:16", "9:16"), ("4:5", "4:5")];

    private readonly Source _source;
    private readonly Func<Format, bool, Options> _optionsFor;
    private readonly IReadOnlyList<Format> _targets;
    private readonly Format _usual;
    private readonly PictureView _view = new() { Margin = new Thickness(Sizes.WindowEdge, 8, Sizes.WindowEdge, 0) };
    private readonly TextBlock _message = Parts.Words("", quiet: true), _size = Parts.Words("", quiet: true, wraps: false), _length = Parts.Words("", quiet: true, wraps: false), _now = Parts.Words("", quiet: true, wraps: false), _where = Parts.Words("", quiet: true, wraps: false);
    private readonly TextBlock _note = Parts.Words("", Sizes.SmallText);
    private readonly CancellationTokenSource _closing = new();
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly System.Windows.Controls.ComboBox? _shapes;
    private readonly Button? _compare, _play, _zoom;
    private Player? _player;
    private readonly Button _done;
    private readonly TextBox? _start, _end, _pages;
    private readonly StackPanel? _endPlace;
    private readonly Grid _strip = new() { Margin = new Thickness(Sizes.WindowEdge, 12, Sizes.WindowEdge, 0), Visibility = Visibility.Collapsed };
    private TimelineBar? _bar;
    private Preview.About? _about;
    private CancellationTokenSource _guessing = new();
    private byte[]? _original;
    private int _shownPictures;
    private bool _isComparing, _isTyping, _isDrawing, _drawAgain, _shapeIsFree, _guessesLater;
    private int _page, _pageCount = 1;
    private Format? _own;

    /// <param name="usual">What the other files in the list become.</param>
    /// <param name="optionsFor">What was chosen for the list, for one of its formats, and for a file that was changed here or not.</param>
    public EditWindow(FileItem item, IReadOnlyList<Format> targets, Format usual, Func<Format, bool, Options> optionsFor)
    {
        (_source, _targets, _usual, _optionsFor) = (item.Source, targets, usual, optionsFor);
        (Edit, Moment, Pages, _own) = (item.Edit, item.Moment, item.Pages, item.Target);
        Title = _source.Name;
        Width = _source.Format.Kind == Kind.Video ? 1000 : 820; // there is more to do with a video
        Height = 660;
        MinWidth = 640;
        MinHeight = 480;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        bool hasPicture = _source.Format.Kind is Kind.Picture or Kind.Video, hasTime = _source.Format.Kind is Kind.Video or Kind.Sound, isPdf = _source.Format == Formats.Pdf;
        var tools = new WrapPanel { Margin = new Thickness(Sizes.WindowEdge, 12, Sizes.WindowEdge, 0) };
        void Tool(FrameworkElement control, double gap = 4)
        {
            control.Margin = new Thickness(0, 0, gap, 4);
            tools.Children.Add(control);
        }

        if (hasTime)
        {
            _play = Parts.IconButton('\uE768', "Play", TogglePlay, showText: true, quiet: false);
            _play.IsEnabled = false; // until it is known how long it is
            _play.MinWidth = 88;
            Tool(_play, 8);
            _now.MinWidth = 52;
            Tool(_now, 8);
        }

        if (hasPicture || isPdf)
        {
            var left = Parts.IconButton('\uE7AD', "Turn left", () => Turn(270));
            ((TextBlock)left.Content).RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
            ((TextBlock)left.Content).RenderTransform = new ScaleTransform(-1, 1);
            Tool(left);
            Tool(Parts.IconButton('\uE7AD', "Turn right", () => Turn(90)));
        }

        if (hasPicture)
        {
            Tool(Parts.IconButton('\uE8AB', "Mirror", Mirror), 12);
            _shapeIsFree = Edit.Crop is { Shape: null };
            string? shape = _shapeIsFree ? "free" : Edit.Crop?.ToString();
            _shapes = Parts.Choice("Crop", Shapes.Select(one => (one.Shape is null or "free" ? Parts.T(one.Name) : one.Name, one.Shape, (string?)null)), shape, ChooseShape, 144);
            _shapes.ToolTip = Parts.T("Crop");
            Tool(_shapes, 12);
        }

        if (isPdf)
        {
            Tool(new Border { Width = 8 });
            Tool(Leaving("‹", "Previous page", -1));
            Tool(_where);
            Tool(Leaving("›", "Next page", 1), 12);
            _pages = Typed("Pages", Pages ?? "", Parts.T("All pages"), 160, "Such as 1-3, 7. All of them if this is empty.", _ => Changed());
            Tool(WindowParts.Row(8, Parts.Words(Parts.T("Pages"), wraps: false), _pages), 12);
        }

        if (hasTime)
        {
            _start = Typed("Start", At > TimeSpan.Zero ? Edit.Time(At) : "", "0:00", 96, "Such as 1:23 or 0:05.5.", _ => TimeTyped());
            _end = Typed("End", Edit.End is { } end ? Edit.Time(end) : "", "", 96, "Such as 1:23 or 0:05.5.", _ => TimeTyped(isEnd: true));
            Tool(WindowParts.Row(4, Here("Start", "Start here", _start), _start), 12);
            Tool(_endPlace = WindowParts.Row(4, Here("End", "End here", _end), _end), 12);
            Tool(_length, 16);
        }

        var about = WindowParts.Row(12);
        if (_targets.Count > 1)
        {
            var target = Parts.Choice("Convert to", _targets.Select(format => (format.Name, format, (string?)null)), Target, format =>
            {
                // What plays then is not what would be taken.
                if (TakesMoment || IsMoment(_source, format))
                    StopPlaying(draws: true);
                _own = format == _usual ? null : format;
                // Who paused it and now wants a picture wants this one.
                if (TakesMoment && _bar is not null)
                {
                    SetMoment(_bar.Position);
                    _ = DrawAsync(); // at the end, it is one a little before
                }

                ShowTimes();
                ShowCut();
                Changed();
            }, 112);
            target.ToolTip = Parts.T("Convert to");
            target.Margin = new Thickness(0, 0, 12, 0);
            about.Children.Add(target);
        }

        if (_source.Format.Kind == Kind.Picture && !_source.IsAnimated)
        {
            _compare = Parts.IconButton('\uE890', "Compare", ToggleCompare, showText: true, quiet: false);
            _compare.ToolTip = Parts.T("The original on the left, the new file on the right.");
            Tool(_compare, 12);
            _zoom = Parts.IconButton('\uE721', "Zoom", () => _view.Zoom(!_view.IsZoomed), showText: true, quiet: false);
            _zoom.Visibility = Visibility.Collapsed;
            _view.Zoomed += () => MarkOn(_zoom, _view.IsZoomed);
            Tool(_zoom, 12);
        }

        about.Children.Add(_size);
        Tool(Parts.IconButton('\uE777', "Reset", Reset, showText: true), 0);

        _message.TextAlignment = TextAlignment.Center;
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.MaxWidth = 480;
        Parts.Announce(_size);
        Parts.KeepOrder(_size);
        AutomationProperties.SetName(_view, _source.Name);
        _view.Cut += () => { SetCrop(_view.Kept); ChangedSoon(); };
        _done = WindowParts.Answer("Done", Finish, does: true);
        _done.IsDefault = true;
        var footer = WindowParts.Footer(about, WindowParts.Answer("Cancel", Close, cancels: true), _done);

        var layout = new Grid();
        bool isSound = _source.Format.Kind == Kind.Sound;
        if (isSound)
        {
            // There is nothing to see but the strip.
            Height = MinHeight = 340;
            _view.Visibility = Visibility.Collapsed;
        }

        foreach (var height in (GridLength[])[isSound ? GridLength.Auto : new(1, GridUnitType.Star), isSound ? new(1, GridUnitType.Star) : GridLength.Auto, GridLength.Auto, GridLength.Auto])
            layout.RowDefinitions.Add(new RowDefinition { Height = height });
        _note.Margin = new Thickness(Sizes.WindowEdge, 4, Sizes.WindowEdge, 0);
        _note.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        Parts.Announce(_note);
        UIElement[] rows = [_view, _strip, new StackPanel { Children = { tools, _note } }, footer];
        for (int row = 0; row < rows.Length; row++)
        {
            Grid.SetRow(rows[row], row);
            layout.Children.Add(rows[row]);
        }

        Grid.SetRowSpan(_message, 2);
        layout.Children.Add(_message);
        Content = layout;
        _soon.Tick += (_, _) => { _soon.Stop(); _ = GuessAsync(); };
        Closed += (_, _) =>
        {
            _soon.Stop();
            _closing.Cancel();
            _guessing.Cancel();
            _player?.Dispose();
        };
        PreviewKeyDown += (_, e) =>
        {
            // As in every player, but not while something is typed or another button has the focus.
            if (_play is null || e.Key != System.Windows.Input.Key.Space || System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.ComboBox or ComboBoxItem)
                return;
            e.Handled = true;
            TogglePlay();
        };
        Loaded += (_, _) => _ = OpenAsync();
        Parts.Dress(this, layout);
    }

    /// <summary>What was changed.</summary>
    public Edit Edit { get; private set; }

    /// <summary>The picture of a video that was chosen, for when it becomes one.</summary>
    public TimeSpan? Moment { get; private set; }

    /// <summary>Where it begins, or the picture that is taken.</summary>
    private TimeSpan At => TakesMoment ? Moment ?? Edit.Start : Edit.Start;

    /// <summary>The pages that were chosen, or null for all.</summary>
    public string? Pages { get; private set; }

    /// <summary>What this one becomes, if it is not what the others do.</summary>
    public Format? OwnTarget => _own;

    /// <summary>Whether it was left with Done.</summary>
    public bool IsDone { get; private set; }

    internal Task Opened { get; private set; } = Task.CompletedTask;

    private Format Target => _own ?? _usual;

    // Showing it

    private Task OpenAsync() => Opened = OpenOnceAsync();

    private async Task OpenOnceAsync()
    {
        _ = SayThatItOpensAsync();
        try
        {
            if (_source.Format.Kind is Kind.Video or Kind.Sound)
            {
                if (!Ffmpeg.IsReady)
                {
                    int megabytes = Ffmpeg.Part.Megabytes;
                    var progress = new Progress<double>(done => _message.Text = done >= 1 ? "" : Parts.T("Getting the part for video and sound, only this once: {0} of {1} MB", (int)(done * megabytes), megabytes));
                    await Task.Run(() => Ffmpeg.Part.GetAsync(((IProgress<double>)progress).Report, _closing.Token));
                }

                _about = await Preview.AboutAsync(_source, _closing.Token);
                ShowStrip(_about);
            }
            else if (_source.Format == Formats.Pdf)
            {
                _pageCount = await Task.Run(() => PdfReader.Count(_source));
                if (Pages is not null)
                    _page = PdfReader.Pages(Pages, _pageCount)[0];
                ShowPlace();
            }

            await DrawAsync();
            _message.Text = "";
            if (_bar is not null)
                _ = FillStripAsync(_bar, _about!);
            await GuessAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warning("edit", _source.Format.Id, ex);
            _message.Text = Parts.T(Problems.Explain(ex));
        }
    }

    /// <summary>Most files are there at once, and then a word that only flashes would be in the way.</summary>
    private async Task SayThatItOpensAsync()
    {
        await Task.Delay(400);
        if (!_closing.IsCancellationRequested && _source.Format.Kind != Kind.Sound && _view.Picture is null && _message.Text.Length == 0)
            _message.Text = Parts.T("Opening...");
    }

    /// <summary>The picture as it is turned now. While one is made, only the newest wish counts.</summary>
    /// <summary>The moment to draw. Behind the last picture there is nothing.</summary>
    private TimeSpan Shown => _bar is null || _about is null ? At : _bar.Position > Last ? Last : _bar.Position;

    private TimeSpan Last => _about!.Length > TimeSpan.FromSeconds(0.1) ? _about.Length - TimeSpan.FromSeconds(0.1) : TimeSpan.Zero;

    private async Task DrawAsync()
    {
        if (_source.Format.Kind == Kind.Sound)
            return;
        if (_isDrawing)
        {
            _drawAgain = true;
            return;
        }

        _isDrawing = true;
        try
        {
            do
            {
                _drawAgain = false;
                bool isVideo = _source.Format.Kind == Kind.Video;
                if (_original is null || isVideo || _source.Format == Formats.Pdf)
                    _original = (await Preview.PictureAsync(_source, Pixels, Shown, _page, _closing.Token)).Png;
                var turned = Edit with { Crop = null };
                byte[] shown = _original;
                if (turned.Turn != 0 || turned.Mirror)
                    shown = await Preview.TurnAsync(_original, turned, _closing.Token);
                _view.Picture = Open(shown);
                ShowCrop();
            }
            while (_drawAgain);
        }
        catch (OperationCanceledException) { }
        finally
        {
            _isDrawing = false;
        }
    }

    internal static BitmapSource Open(byte[] png)
    {
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.StreamSource = new MemoryStream(png);
        picture.EndInit();
        picture.Freeze();
        return picture;
    }

    private void ShowStrip(Preview.About about)
    {
        if (about.Length <= TimeSpan.FromSeconds(0.2))
            return;
        var timeline = RecordingTimeline.Whole(about.Length);
        if (Edit.End is { } end)
            timeline = timeline.WithEnd(end);
        timeline = timeline.WithStart(Edit.Start);
        _bar = new TimelineBar(timeline) { Height = 74 };
        AutomationProperties.SetName(_bar, Parts.T("Drag the ends to cut it."));
        _bar.Changing += (next, _) =>
        {
            if (TakesMoment)
            {
                SetMoment(_bar.Position);
                return;
            }

            _bar.Timeline = next;
            StopPlaying(draws: false);
            Edit = Edit with { Start = next.Start, End = next.End < next.Duration ? next.End : null };
            _isTyping = true;
            _start!.Text = Edit.Start > TimeSpan.Zero ? Edit.Time(Rounded(Edit.Start)) : "";
            _end!.Text = Edit.End is { } last ? Edit.Time(Rounded(last)) : "";
            _isTyping = false;
            ShowLength();
            ChangedSoon();
        };
        _bar.PositionChanged += at =>
        {
            StopPlaying(draws: false);
            ShowNow();
            if (TakesMoment)
                SetMoment(at);
            _ = DrawAsync();
        };
        _play!.IsEnabled = true;
        _bar.MoveTo(At);
        ShowNow();
        _strip.Children.Add(_bar);
        _strip.Visibility = Visibility.Visible;
        _end!.PlaceholderText = Edit.Time(Rounded(about.Length));
        ShowCut();
    }

    /// <summary>Down, because the picture that is shown began a little before, and the next one is another.</summary>
    private static TimeSpan Rounded(TimeSpan time) => TimeSpan.FromMilliseconds(Math.Floor((time.TotalMilliseconds + 0.5) / 10) * 10);

    private async Task FillStripAsync(TimelineBar bar, Preview.About about)
    {
        const int Count = 12;
        _shownPictures++;
        try
        {
            if (about.Size.Width > 0)
            {
                await Preview.MomentsAsync(_source, about.Length, Count, 56, (index, png) => Dispatcher.BeginInvoke(() => bar.AddPicture(index, Count, Open(png))), _closing.Token);
                return;
            }

            // A sound has no picture, so the strip is large and shows where it is loud.
            (bar.Height, bar.MaxHeight) = (double.NaN, 160); // less when the words below need two lines
            var wave = await Preview.WaveAsync(_source, Count, 1200, 142, _closing.Token);
            for (int i = 0; i < Count; i++)
                bar.AddPicture(i, Count, Open(wave[i]));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warning("edit.strip", _source.Format.Id, ex); // it can be cut without them
        }
        finally
        {
            _shownPictures--;
        }
    }

    /// <summary>A picture of a video is a moment of it, so it has no end.</summary>
    internal static bool IsMoment(Source source, Format target) => source.Format.Kind == Kind.Video && target.Kind == Kind.Picture && target != Formats.Gif;

    private bool TakesMoment => IsMoment(_source, Target);

    /// <summary>The picture that is shown is the one that is taken.</summary>
    private void SetMoment(TimeSpan at)
    {
        Moment = at > Last ? Last : at;
        ShowTimes();
        ShowCut();
        ChangedSoon();
    }

    /// <summary>What is chosen, in the two boxes.</summary>
    private void ShowTimes()
    {
        if (_start is null || _end is null)
            return;
        _isTyping = true;
        _start.Text = At > TimeSpan.Zero ? Edit.Time(Rounded(At)) : "";
        _end.Text = Edit.End is { } end ? Edit.Time(Rounded(end)) : "";
        _isTyping = false;
        MarkWrong(_start, false);
        MarkWrong(_end, false);
        Refuse(null);
    }

    /// <summary>What is taken: a part of it, or a moment.</summary>
    private void ShowCut()
    {
        if (_bar is not null && _about is not null)
        {
            var whole = RecordingTimeline.Whole(_about.Length);
            _bar.Timeline = TakesMoment ? whole : whole.WithEnd(Edit.End ?? _about.Length).WithStart(Edit.Start);
            if (TakesMoment && _player is null && _bar.Position != At)
                _bar.MoveTo(At);
            ShowNow();
        }

        ShowLength();
    }

    private void ShowNow() => _now.Text = TakesMoment ? "" : TimelineBar.Format(_bar!.Position);

    /// <summary>A word that is also a button: who found the right moment doesn't have to type it.</summary>
    private Button Here(string word, string name, TextBox box)
    {
        var button = Parts.IconButton(' ', name, () =>
        {
            if (_bar is null)
                return;
            var at = _bar.Position;
            StopPlaying(draws: false);
            // The picture that is shown is the last one that stays.
            box.Text = Edit.Time(Rounded(word == "End" ? at + TimeSpan.FromMilliseconds(10) : at)); // the rest happens as if it was typed
        }, quiet: false);
        button.Width = double.NaN;
        button.Padding = new Thickness(8, 0, 8, 0);
        button.Content = Parts.Words(Parts.T(word), wraps: false);
        return button;
    }

    private void ShowLength()
    {
        bool isMoment = TakesMoment;
        if (_endPlace is not null)
            _endPlace.Visibility = isMoment ? Visibility.Collapsed : Visibility.Visible;
        if (_now.Parent is not null)
            _now.Visibility = isMoment ? Visibility.Collapsed : Visibility.Visible;
        if (_about is null)
            return;
        if (isMoment)
        {
            _length.Text = Parts.T("One picture, at {0}", Edit.Time(Rounded(_player is null || _bar is null ? At : _bar.Position)));
            return;
        }

        var length = (Edit.End ?? _about.Length) - Edit.Start;
        _length.Text = Parts.T("{0} long", Edit.Time(Rounded(length)));
    }

    // Changing it

    private void Turn(int degrees)
    {
        // Turned after it was mirrored is the other way around for the file, which is turned first.
        Edit = Edit with { Turn = (Edit.Turn + (Edit.Mirror ? 360 - degrees : degrees)) % 360, Crop = Edit.Crop is null ? null : TurnedCrop(Edit.Crop, degrees) };
        Changed(draw: true);
    }

    private static Crop TurnedCrop(Crop crop, int degrees) => crop switch
    {
        { Shape: { } } => crop,
        _ when degrees == 90 => Crop.Part(1 - crop.Top - crop.Height, crop.Left, crop.Height, crop.Width),
        _ => Crop.Part(crop.Top, 1 - crop.Left - crop.Width, crop.Height, crop.Width),
    };

    private void Mirror()
    {
        Edit = Edit with { Mirror = !Edit.Mirror, Crop = Edit.Crop is { Shape: null } crop ? Crop.Part(1 - crop.Left - crop.Width, crop.Top, crop.Width, crop.Height) : Edit.Crop };
        Changed(draw: true);
    }

    private void ChooseShape(string? shape)
    {
        StopComparing();
        _shapeIsFree = shape == "free";
        Edit = Edit with { Crop = shape is null ? null : shape == "free" ? Edit.Crop is null ? Crop.Part(0.1, 0.1, 0.8, 0.8) : SharesOf(_view.Kept) : Crop.Parse(shape) };
        ShowCrop();
        Changed();
    }

    private void ShowCrop()
    {
        if (Edit.Crop is not { } crop)
        {
            _view.Shape = null;
            _view.Kept = null;
        }
        else if (crop.Shape is { } shape)
        {
            _view.Shape = shape;
        }
        else
        {
            // Moved by hand, a frame keeps the shape that was chosen.
            _view.Shape = null;
            _view.Kept = new Rect(crop.Left, crop.Top, crop.Width, crop.Height);
            _view.KeepShape(_shapeIsFree ? null : ShapeChosen);
        }
    }

    private double? ShapeChosen => _shapes?.SelectedItem is ComboBoxItem { Tag: string text } ? Crop.Parse(text)?.Shape : null;

    private void SetCrop(Rect? kept) => Edit = Edit with { Crop = SharesOf(kept) };

    private static Crop? SharesOf(Rect? kept) => kept is { } part ? Crop.Part(Math.Round(part.X, 4), Math.Round(part.Y, 4), Math.Round(part.Width, 4), Math.Round(part.Height, 4)) : null;

    private Button Leaving(string arrow, string name, int by)
    {
        var button = Parts.IconButton(' ', name, () => Leaf(by));
        button.Content = Parts.Words(arrow, 20, wraps: false);
        return button;
    }

    private void Leaf(int by)
    {
        int next = Math.Clamp(_page + by, 0, _pageCount - 1);
        if (next == _page)
            return;
        _page = next;
        ShowPlace();
        _ = DrawAsync();
    }

    private void ShowPlace() => _where.Text = Parts.T("{0} of {1}", _page + 1, _pageCount);

    // Playing it

    private void TogglePlay()
    {
        if (_player is not null)
        {
            StopPlaying(draws: true);
            return;
        }

        if (_bar is null || _about is null)
            return;
        var (first, last) = TakesMoment ? (TimeSpan.Zero, _about.Length) : (Edit.Start, Edit.End ?? _about.Length);
        var from = _bar.Position < first || _bar.Position >= last - TimeSpan.FromSeconds(0.2) ? first : _bar.Position;
        // To find out the size takes every core, and then a slow computer can't play. That can wait.
        if (_soon.IsEnabled || _size.Text.EndsWith('…'))
        {
            _guessesLater = true;
            _soon.Stop();
            _guessing.Cancel();
            _size.Text = ByteSize.Show(_source.Size);
        }

        MarkPlaying(true);
        Player player = null!;
        player = _player = new Player(_source, from, last, Edit, 720, (at, frame) => Dispatcher.Invoke(() =>
        {
            if (_player != player)
                return;
            _bar.MoveTo(at);
            ShowNow();
            if (TakesMoment)
                ShowLength();
            if (frame is not null)
                _view.Picture = Drawn(frame);
        }));
        _ = EndAsync(player);
    }

    private async Task EndAsync(Player player)
    {
        try
        {
            await player.Work;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warning("edit.play", _source.Format.Id, ex);
        }

        if (_player == player)
            StopPlaying(draws: true);
    }

    /// <param name="draws">Whether the picture of this moment is to be shown as sharp as it is.</param>
    private void StopPlaying(bool draws)
    {
        if (_player is not { } player)
            return;
        _player = null;
        player.Dispose();
        MarkPlaying(false);
        if (_guessesLater && !_closing.IsCancellationRequested)
            ChangedSoon();
        _guessesLater = false;
        if (TakesMoment && _bar is not null)
            SetMoment(_bar.Position);
        if (draws && !_closing.IsCancellationRequested)
            _ = DrawAsync();
    }

    private void MarkPlaying(bool isPlaying)
    {
        var parts = ((StackPanel)_play!.Content).Children;
        string name = Parts.T(isPlaying ? "Pause" : "Play");
        (((TextBlock)parts[0]).Text, ((TextBlock)parts[1]).Text) = (isPlaying ? PauseIcon : "\uE768", name);
        AutomationProperties.SetName(_play, name);
    }

#if WINDOWS
    private const string PauseIcon = "\uE769";
#else
    private const string PauseIcon = "\uF508";
#endif

    private static BitmapSource Drawn(Player.Frame frame)
    {
        var picture = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Pixels, frame.Width * 4);
        picture.Freeze();
        return picture;
    }

    private void TimeTyped(bool isEnd = false)
    {
        if (_isTyping)
            return;
        StopPlaying(draws: false);
        var (start, end) = (_start!.Text.Trim(), _end!.Text.Trim());
        TimeSpan? from = start.Length == 0 ? TimeSpan.Zero : Edit.ParseTime(start), to = end.Length == 0 ? null : Edit.ParseTime(end);
        bool fromIsRight = from is not null && (_about is null || from < _about.Length), toIsRight = end.Length == 0 || TakesMoment || to is not null && to > (from ?? TimeSpan.Zero);
        MarkWrong(_start, !fromIsRight);
        MarkWrong(_end, !toIsRight);
        Refuse(fromIsRight && toIsRight ? null
            : from is null || !toIsRight && to is null ? Parts.T("Write a time like 1:23 or 0:05.5.")
            : !fromIsRight ? Parts.T("It is only {0} long.", Edit.Time(Rounded(_about!.Length)))
            : Parts.T("The end has to come after the start."));
        if (!_done.IsEnabled)
        {
            _length.Text = "";
            return;
        }

        if (TakesMoment)
            Moment = from;
        else
            Edit = Edit with { Start = from!.Value, End = _about is not null && to >= _about.Length ? null : to };
        if (_bar is not null && _about is not null)
        {
            // Who sets the end wants to see the end.
            _bar.MoveTo(isEnd && Edit.End is { } last ? last : At);
        }

        ShowCut();
        _ = DrawAsync();
        ChangedSoon();
    }

    /// <summary>Says why it can't be done like this, or that it can.</summary>
    private void Refuse(string? why)
    {
        _done.IsEnabled = why is null;
        _size.SetResourceReference(TextBlock.ForegroundProperty, why is null ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");
        if (why is null)
            return;
        _soon.Stop();
        _guessing.Cancel();
        _size.Text = why;
    }

    private static void MarkWrong(TextBox box, bool wrong)
    {
        if (wrong)
            box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "SystemFillColorCriticalBrush");
        else
            box.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
    }

    private static TextBox Typed(string name, string text, string hint, double width, string help, Action<string> changed)
    {
        var box = new TextBox { Text = text, PlaceholderText = hint, Width = width, Height = Sizes.ControlHeight, Padding = new Thickness(10, 4, 10, 4), ClearButtonEnabled = false, MaxLength = 60, FontSize = Sizes.Text, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = Parts.T(help) };
        AutomationProperties.SetName(box, Parts.T(name));
        AutomationProperties.SetHelpText(box, Parts.T(help));
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    private void Reset()
    {
        StopPlaying(draws: false);
        (Edit, Moment, Pages) = (Edit.None, null, null);
        _isTyping = true;
        if (_pages is not null)
            _pages.Text = "";
        if (_start is not null && _end is not null)
        {
            _start.Text = _end.Text = "";
            MarkWrong(_start, false);
            MarkWrong(_end, false);
        }

        _isTyping = false;
        Refuse(null);
        if (_shapes is not null)
            _shapes.SelectedIndex = 0;
        if (_bar is not null && _about is not null)
        {
            _bar.Timeline = RecordingTimeline.Whole(_about.Length);
            _bar.MoveTo(At);
            ShowNow();
        }

        ShowLength();
        ShowCrop();
        Changed(draw: true);
    }

    private void Changed(bool draw = false)
    {
        if (draw)
            StopPlaying(draws: false);
        if (_pages is not null)
        {
            string text = _pages.Text.Trim();
            string? why = null;
            int first = 0;
            try { first = PdfReader.Pages(text, _pageCount)[0]; }
            catch (ConversionException ex) { why = Parts.T(ex.Reason); }
            MarkWrong(_pages, why is not null);
            Refuse(why);
            if (why is not null)
                return;
            // It shows the first page that is taken.
            if (Pages != (Pages = text.Length == 0 ? null : text) && _page != first)
            {
                _page = first;
                ShowPlace();
                draw = true;
            }
        }

        if (draw)
            _ = DrawAsync();
        ChangedSoon();
    }

    // What it becomes

    private Options Options() => _optionsFor(Target, Edit != Edit.None || Pages is not null) with { Edit = FileItem.EditFor(_source, Target, Edit, Moment), Pages = Pages };

    private void ChangedSoon()
    {
        _guessing.Cancel();
        _soon.Stop();
        _soon.Start();
    }

    private async Task GuessAsync()
    {
        if (_player is not null)
        {
            _guessesLater = true;
            _size.Text = ByteSize.Show(_source.Size);
            return;
        }

        _guessing.Cancel();
        var guessing = _guessing = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        string before = ByteSize.Show(_source.Size);
        _size.Text = $"{before} → …";
        _note.Visibility = Visibility.Collapsed;
        try
        {
            if (_isComparing && Target.Kind is Kind.Picture or Kind.Document)
            {
                var (png, size, _) = await Preview.ResultAsync(_source, Target, Options(), Pixels, guessing.Token);
                guessing.Token.ThrowIfCancellationRequested();
                _view.Names = ($"{Parts.T("Before")}  {before}", $"{Parts.T("After")}  {ByteSize.Show(size.Bytes)}");
                _view.Result = Open(png);
                _size.Text = $"{before} → {ByteSize.Show(size.Bytes)}{FileGroup.Describe(size)}";
                return;
            }

            var guess = await Preview.SizeAsync(_source, Target, Options(), guessing.Token);
            guessing.Token.ThrowIfCancellationRequested();
            _size.Text = guess is not { Problem: null } found ? before : (found.IsExact ? $"{before} → {ByteSize.Show(found.Bytes)}" : Parts.T("{0} → about {1}", before, ByteSize.Show(found.Bytes))) + FileGroup.Describe(found);
            if ((guess?.Problem ?? guess?.Note) is { } note)
            {
                _note.Text = Parts.T(note);
                _note.Visibility = Visibility.Visible;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StopComparing();
            _size.Text = Parts.T(Problems.Explain(ex));
        }
    }

    private void ToggleCompare()
    {
        if (_isComparing)
        {
            StopComparing();
            return;
        }

        _isComparing = true;
        MarkCompare();
        _original = null; // in full
        _ = DrawAsync();
        _ = GuessAsync();
    }

    private void StopComparing()
    {
        _isComparing = false;
        _view.Result = null;
        _view.Zoom(false);
        MarkCompare();
    }

    private void MarkCompare()
    {
        _view.IsWaiting = _isComparing;
        if (_zoom is not null)
            _zoom.Visibility = _isComparing ? Visibility.Visible : Visibility.Collapsed;
        if (_compare is not null)
            MarkOn(_compare, _isComparing);
    }

    private static void MarkOn(Button button, bool on)
    {
        button.Appearance = on ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary;
        foreach (var part in ((StackPanel)button.Content).Children.OfType<TextBlock>())
            part.SetResourceReference(TextBlock.ForegroundProperty, on ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush");
    }

    private void Finish()
    {
        StopPlaying(draws: false); // what is seen is what is taken
        IsDone = true;
        Close();
    }

    // For tests and pictures

    internal void CompareForTest() => ToggleCompare();

    /// <summary>Whether it shows everything that it is going to show.</summary>
    internal bool IsReadyForTest => IsLoaded && Opened.IsCompleted && !_isDrawing && !_soon.IsEnabled && _size.Text.Length > 0 && !_size.Text.EndsWith('…') && _shownPictures <= 0;

    internal PictureView ViewForTest => _view;
    internal void PlayForTest() => TogglePlay();
    internal bool IsPlayingForTest => _player is not null;
    internal TimeSpan PositionForTest => _bar?.Position ?? default;
    internal string SizeForTest => _size.Text;
}
