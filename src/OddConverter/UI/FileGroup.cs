using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using OddConverter.Engine;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using Message = OddConverter.Engine.Message;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>A file in the window, and how it is going.</summary>
internal sealed class FileItem(Source source)
{
    public Source Source { get; } = source;

    /// <summary>Once it is converted or about to be.</summary>
    public Job? Job { get; set; }

    public State State => Job?.State ?? State.Waiting;

    /// <summary>What someone changed about it.</summary>
    public Edit Edit { get; set; } = Edit.None;

    /// <summary>The picture of a video that is wanted, if it becomes one. What is cut off it is something else.</summary>
    public TimeSpan? Moment { get; set; }

    /// <summary>What is known about the result before it is made, and isn't what someone would expect.</summary>
    public Message? Ahead { get; set; }

    /// <summary>What is changed about it when it becomes this.</summary>
    public Edit EditFor(Format target) => EditFor(Source, target, Edit, Moment);

    /// <summary>A picture of a video is a moment of it, so it has no end.</summary>
    internal static Edit EditFor(Source source, Format target, Edit edit, TimeSpan? moment) => EditWindow.IsMoment(source, target) ? edit with { Start = moment ?? edit.Start, End = null } : edit;

    /// <summary>The pages of a PDF that are wanted. Null is all.</summary>
    public string? Pages { get; set; }

    /// <summary>What this one becomes, if it is not what the others do.</summary>
    public Format? Target { get; set; }

    /// <summary>The same, while all of them become one file and it can't have its own.</summary>
    public Format? OwnTarget { get; set; }

    /// <summary>What is in it, small, once that is known.</summary>
    public System.Windows.Media.Imaging.BitmapSource? Small
    {
        get => _small;
        set
        {
            _small = value;
            SmallCame?.Invoke();
        }
    }

    private System.Windows.Media.Imaging.BitmapSource? _small;

    /// <summary>For the row that shows it.</summary>
    public Action? SmallCame { get; set; }

    /// <summary>What was changed, in a few words, or nothing.</summary>
    /// <param name="target">What it becomes.</param>
    public string Changes(Format target)
    {
        var words = new List<string>();
        if (EditWindow.IsMoment(Source, target))
            words.Add(Edit.Time(Edit.Rounded(EditFor(target).Start)));
        else if (Edit.Start > TimeSpan.Zero || Edit.End is not null)
            words.Add($"{Edit.Time(Edit.Rounded(Edit.Start))} – {(Edit.End is { } end ? Edit.Time(Edit.Rounded(end)) : Parts.T("End"))}");
        if (Edit.Turn != 0)
            words.Add($"{(Edit.Turn == 270 ? -90 : Edit.Turn)}°");
        if (Edit.Mirror)
            words.Add(Parts.T("Mirrored"));
        if (Edit.Crop is { } crop)
            words.Add(crop.Shape is null ? Parts.T("Cropped") : $"{Parts.T("Cropped")} {crop}");
        if (Pages is not null)
            words.Add($"{Parts.T("Pages")} {Pages}");
        return string.Join(" · ", words);
    }
}

/// <summary>
/// Files of the same kind, which all become the same: what they become, how, and the list of them. Mixed files are
/// several of these below each other.
/// </summary>
internal sealed class FileGroup
{
    private const int RowsAtOnce = 100;

    private readonly StackPanel _rows = new();
    private readonly TextBlock _title;
    private readonly StackPanel _choices = new() { Orientation = System.Windows.Controls.Orientation.Horizontal };
    private readonly StackPanel _more = new() { Margin = new Thickness(0, 4, 0, 12), Visibility = Visibility.Collapsed };
    private readonly Button _moreButton;
    private readonly Dictionary<FileItem, FileRow> _shown = [];
    private int _room = RowsAtOnce;
    private bool _targetWasChosen, _wayWasChosen, _isLocked, _isGuessing, _isNext;
    private Choices _chosen = new();
    private readonly TextBlock _guess = Parts.Words("", Sizes.SmallText, quiet: true, wraps: false);
    private readonly StackPanel _titles = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }, _below = new() { Margin = new Thickness(28, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CancellationTokenSource _guessing = new();

    public FileGroup(FileItem first)
    {
        Key = KeyOf(first.Source);
        Kind = first.Source.Format.Kind;
        _title = Parts.Words("", wraps: false);
        _title.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level2);
        _moreButton = Parts.IconButton('\uE9E9', "More options", ToggleMore);
        _moreButton.Width = double.NaN;
        _moreButton.MinWidth = Look.IconButtonWidth;

        var icon = Parts.Glyph(IconOf(first.Source));
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(_choices, Dock.Right);
        Parts.KeepOrder(_guess);
        var head = new DockPanel { MinHeight = 48, Children = { icon, _choices, _titles } };
        _titles.Children.Add(_title);
        _titles.Children.Add(_guess);
        _soon.Tick += (_, _) => { _soon.Stop(); _ = GuessAsync(); };
        View = Parts.Card(new StackPanel { Children = { head, _below, _more, _rows } }, new Thickness(16, 4, 8, 4));
        View.Margin = new Thickness(0, 0, 0, 12);
        View.SizeChanged += (_, _) => { NameMore(); PlaceSize(); };
        Add([first]);
    }

    public string Key { get; }
    public Kind Kind { get; }
    public Border View { get; }
    public List<FileItem> Items { get; } = [];
    public Format Target { get; private set; } = null!;
    public Choices Chosen => _chosen;

    /// <summary>Something was chosen or taken out, so what is done may have to be done again.</summary>
    public event Action? Changed;

    /// <summary>There are other rows.</summary>
    public event Action? RowsChanged;

    /// <summary>The last file was taken out.</summary>
    public event Action<FileGroup>? Emptied;

    internal bool IsLocked => _isLocked;

    /// <summary>What belongs together in the window: files that can become the same.</summary>
    public static string KeyOf(Source source) => source switch
    {
        { Format.Kind: Kind.Picture, IsAnimated: true } => "animation",
        { Format.Kind: Kind.Document or Kind.Data } => source.Format.Id + (source.IsList ? "-list" : ""),
        _ => source.Format.Kind.ToString().ToLowerInvariant(),
    };

    private string Title => Key switch
    {
        "animation" => "Animations", "picture" => "Pictures", "video" => "Videos", "sound" => "Sound", "subtitles" => "Subtitles", "table" => "Tables",
        _ => Items[0].Source.Format.Name,
    };

    internal static char IconOf(Source source) => source.Format.Kind switch
    {
        Kind.Picture => '\uE91B', Kind.Video => '\uE714', Kind.Sound => '\uE767', Kind.Subtitles => '\uE7F0', Kind.Table => '\uE80A', Kind.Data => '\uE943', _ => '\uE8A5',
    };

    public void Add(IEnumerable<FileItem> items)
    {
        Items.AddRange(items);
        ChooseTarget();
        ShowChoices();
        ShowRows();
    }

    public void Remove(FileItem item)
    {
        Items.Remove(item);
        if (Items.Count == 0)
        {
            Emptied?.Invoke(this);
            return;
        }

        // What is chosen stays, also when nobody touched it: it was there to be seen.
        if (!TakeOver() && !Targets().Contains(Target))
            ChooseTarget();
        else if (!Ways().Any(way => way.Name == _chosen.Way))
            Fit();
        ShowChoices();
        ShowRows();
        Changed?.Invoke();
    }

    /// <summary>Whether all of them have the format already that they get, so that they only become smaller.</summary>
    private bool IsAgain => Items.TrueForAll(item => item.Source.Format == Target);

    private static bool IsEdited(FileItem item) => item.Edit != Edit.None || item.Pages is not null;

    /// <summary>Whether something that is written in the files is to be taken out. Then the pictures should stay as they are.</summary>
    private bool IsForDetails => Kind == Kind.Picture && (_chosen.RemoveLocation == true || _chosen.RemoveDetails);

    /// <summary>What any of them can become, the best for most of them first.</summary>
    private IReadOnlyList<Format> Targets() =>
        [.. Items.GroupBy(item => (item.Source.Format, item.Source.IsAnimated)).OrderByDescending(same => same.Count()).SelectMany(same => Formats.TargetsOf(same.First().Source)).Distinct()];

    private void ChooseTarget()
    {
        var targets = Targets();
        if ((_targetWasChosen || _wayWasChosen) && targets.Contains(Target))
            return;
        // As the last time, but nobody drops a folder of JPGs to get JPGs unless they say so.
        var last = Preferences.Current.LastTargets.TryGetValue(Key, out var id) ? targets.FirstOrDefault(format => format.Id == id) : null;
        Target = last is not null && !Items.TrueForAll(item => item.Source.Format == last) ? last : targets[0];
        Fit();
    }

    /// <summary>The only file has no format of its own: the list shows it.</summary>
    private bool TakeOver()
    {
        if (Items is not [{ Target: { } own } only])
            return false;
        (only.Target, Target, _targetWasChosen) = (null, own, true);
        Fit();
        return true;
    }

    /// <summary>What was chosen, for the format that is chosen now.</summary>
    private void Fit()
    {
        // A PNG has no "Smaller file". Who only looks at that and goes back to WebP still wants it.
        if (_wayWasChosen && _chosen.Way is not null && _chosen.Way != _fitted)
            _wish = _chosen.Way;
        var ways = Ways();
        _chosen = _chosen with { For = Key, To = Target.Id, Way = (_wayWasChosen ? ways.FirstOrDefault(way => way.Name == _wish) : null)?.Name ?? ways.FirstOrDefault()?.Name };
        _fitted = _chosen.Way == _wish ? null : _chosen.Way;
    }

    /// <summary>The way that someone chose, and the one that is there instead because the format doesn't have it.</summary>
    private string? _wish, _fitted;

    /// <summary>The ways to make this format, the best for most people first.</summary>
    private IReadOnlyList<Preset> Ways() => Ways(Target, IsAgain, Items.Exists(item => item.Edit != Edit.None), Items.TrueForAll(IsEdited));

    private IReadOnlyList<Preset> Ways(Format target, bool isAgain, bool anyEdited, bool allEdited)
    {
        var ways = Preset.For(Kind, target, isAgain);
        // It is not the same anymore once it is turned or smaller.
        if (_chosen.Side is not null || _chosen.Quality is not null || anyEdited)
            ways = [.. ways.Where(way => way != Preset.Untouched)];
        // The same format again is for getting smaller files.
        if (ways.Contains(Preset.Untouched) && IsForDetails)
            return [Preset.Untouched, .. ways.Where(way => way != Preset.Untouched)];
        // Who only drops them again wants them smaller. Who takes out pages, or turns a photo, wants it to look the same.
        return isAgain && !IsForDetails && !allEdited && ways.Count > 1 && !BecomesOne ? [.. ways.OrderBy(way => way.Name == Preset.Small.Name ? 0 : 1)] : ways;
    }

    /// <summary>Whether all of them become one file. PDFs do, because that is what most people have several of them for.</summary>
    public bool BecomesOne => WouldBeOne(Target);

    private bool WouldBeOne(Format target) => Items.Count > 1 && (Choices.CanJoin(Kind, target) ? _chosen.Together ?? Kind == Kind.Document : Kind == Kind.Picture && target == Formats.Pdf && _chosen.Together != false);

    /// <summary>Presets of their own that fit these files.</summary>
    private IEnumerable<Choices> Own() => Preferences.Current.Presets.Where(own => own.Target is { } target && Targets().Contains(target));

    private void ShowChoices() => Parts.KeepFocus(_choices, MakeChoices);

    /// <summary>All of them become one of this.</summary>
    private sealed record One(Format Format);

    /// <summary>Whether that is beside the format, where nobody has to look for it. It is what most people want to join.</summary>
    private bool OffersOne(Format format) => Items.Count > 1 && Kind is Kind.Video or Kind.Sound && (format == Formats.Mp4 || format == Formats.Mp3) && Choices.CanJoin(Kind, format);

    private IEnumerable<(string, object, string?)> FormatChoices()
    {
        foreach (var format in Targets())
        {
            string one = Parts.T("One {0}", format.Name);
            if (OffersOne(format))
            {
                yield return (format.Name, format, null);
                yield return (one, new One(format), Parts.T("Join into one"));
            }
            else
            {
                yield return (WouldBeOne(format) ? one : format.Name, format, null);
            }
        }
    }

    private void Choose(object chosen)
    {
        var format = chosen as Format ?? ((One)chosen).Format;
        if (OffersOne(format))
            _chosen = (_chosen.Name is null ? _chosen : new Choices()) with { Together = chosen is One ? true : null };
        Choose(format);
    }

    /// <summary>All of them become this.</summary>
    internal void Choose(Format format)
    {
        Target = format;
        _targetWasChosen = true;
        BecomeAlike();
        // A preset is for its format. Its size must not stay behind where nobody sees it.
        _chosen = _chosen.Name is not null ? new Choices() : _chosen with { Quality = TakesQuality ? _chosen.Quality : null, Bitrate = TakesBitrate ? _chosen.Bitrate : null };
        Fit();
        // Who once made a GIF of a video doesn't want that of the next film.
        if (Kind != Kind.Video || format.Kind == Kind.Video)
            Preferences.Change(preferences => preferences.LastTargets[Key] = format.Id);
        Again();
    }

    private void MakeChoices()
    {
        _wrong.Clear(); // the fields are made anew, or are gone
        _title.Text = $"{Parts.T(Title)} ({Items.Count.ToString("N0", CultureInfo.CurrentCulture)})";
        _choices.Children.Clear();
        var target = Parts.Choice("Convert to", FormatChoices(), OffersOne(Target) && BecomesOne ? new One(Target) : Target, Choose, 112);
        _choices.Children.Add(target);

        _ways = Ways().Count > 0 ? MakeWays() : null;
        if (_ways is not null)
            _choices.Children.Add(_ways);

        if (AsksSize)
        {
            var size = Field("Largest size", _chosen.Size, "10 MB", 80, text => (_chosen = _chosen with { Size = text }, IsRight: ByteSize.Parse(text) is not null).IsRight, Parts.T("For example 10 MB or 500 KB."));
            size.Margin = new Thickness(8, 0, 0, 0);
            _choices.Children.Add(size);
        }

        _more.Children.Clear();
        if (MoreOptions() is { } more)
        {
            _more.Children.Add(more);
            _moreButton.Margin = new Thickness(4, 0, 0, 0);
            _choices.Children.Add(_moreButton);
            _saysMore = null;
            NameMore();
        }
        else
        {
            _more.Visibility = Visibility.Collapsed;
        }
    }

    private System.Windows.Controls.ComboBox? _ways;
    private const string Own_ = "~";

    private bool TakesQuality => Target == Formats.Jpg || Target == Formats.WebP || Target == Formats.Avif || Target == Formats.Jxl;
    private bool TakesBitrate => Target == Formats.Mp3 || Target == Formats.M4a || Target == Formats.Ogg || Target == Formats.Opus;

    private System.Windows.Controls.ComboBox MakeWays()
    {
        var own = Own().ToList();
        List<(string, string, string?)> items = [.. Ways().Select(way => (Parts.T(way.Name) + (way.Name == Preset.Discord.Name ? " (20 MB)" : ""), way.Name, (string?)Parts.T(way.Note))), .. own.Select(preset => (preset.Name!, "=" + preset.Name, (string?)Parts.T("Your own preset, for {0}.", preset.Target!.Name)))];
        string now = own.Find(preset => (preset with { For = Key }) == (_chosen with { For = Key })) is { } same ? "=" + same.Name : _chosen.Way!;
        // A number below says more than "Best quality", and is what counts.
        if (now == _chosen.Way && (_chosen.Quality is not null || _chosen.Bitrate is not null))
            items.Insert(0, (Parts.T("Own settings"), now = Own_, null));
        items.Add((Parts.T("Save as preset..."), "+", null));
        var ways = Parts.Choice("Quality and size", items, now, ChooseWay, 168);
        ways.MaxWidth = 240;
        ways.Margin = new Thickness(8, 0, 0, 0);
        return ways;
    }

    /// <summary>After something below it changed. Nothing else is made anew, because someone is typing there.</summary>
    private void ShowWays()
    {
        if (_ways is null || _choices.Children.IndexOf(_ways) is not (>= 0 and var place))
            return;
        _choices.Children.RemoveAt(place);
        _choices.Children.Insert(place, _ways = MakeWays());
    }

    /// <summary>
    /// A file with a format of its own keeps it, which its row shows. But a PDF of three photos in which two are missing would
    /// be bad to find out later.
    /// </summary>
    private void BecomeAlike()
    {
        foreach (var item in Items)
        {
            var own = item.Target ?? item.OwnTarget;
            own = own == Target ? null : own;
            (item.Target, item.OwnTarget) = (BecomesOne ? null : own, BecomesOne ? own : null);
        }
    }

    private Preset? Way => Ways().FirstOrDefault(way => way.Name == _chosen.Way);
    private bool AsksSize => Way is { AsksSize: true };

    internal void ChooseWay(string name)
    {
        if (name == Own_)
            return;
        if (name == "+")
        {
            if (NameWindow.Ask(Window.GetWindow(View), SuggestedName()) is { Length: > 0 } title)
            {
                var kept = _chosen with { Name = title };
                Preferences.Change(preferences =>
                {
                    preferences.Presets.RemoveAll(other => title.Equals(other.Name, StringComparison.OrdinalIgnoreCase));
                    preferences.Presets.Add(kept);
                });
                _chosen = kept;
            }

            View.Dispatcher.BeginInvoke(ShowChoices); // the list still shows "Save as preset..."
            return;
        }

        _wayWasChosen = true;
        (_wish, _fitted) = (null, null);
        if (name.StartsWith('=') && Own().FirstOrDefault(own => own.Name == name[1..]) is { } preset)
        {
            _chosen = preset with { For = Key };
            Target = preset.Target!;
            _targetWasChosen = true;
            BecomeAlike();
            Fit();
        }
        else
        {
            // Another way instead of a preset begins without what the preset had.
            _chosen = (_chosen.Name is null ? _chosen : new Choices { To = _chosen.To, For = Key }) with { Way = name, Name = null, Quality = null, Bitrate = null };
            _wish = name;
        }

        Again();
    }

    private string SuggestedName() => $"{Target.Name}, {(_chosen.Side is { } side ? side.EndsWith('%') ? side : side + " px" : AsksSize ? _chosen.Size : Parts.T(_chosen.Way ?? ""))}";

    /// <summary>The same in another language.</summary>
    public void Rebuild()
    {
        ShowChoices();
        ShowRows();
    }

    /// <summary>Something else was chosen, so files that are done can be converted again.</summary>
    private void Again()
    {
        Forget();
        ShowChoices();
        ShowRows();
        Changed?.Invoke();
    }

    /// <summary>They have to be converted again. Those that are being converted still are: the settings can be changed meanwhile, for the next time.</summary>
    private void Forget()
    {
        if (!_isLocked)
            Items.ForEach(item => item.Job = null);
    }

    /// <summary>A setting below changed. The controls stay, because one of them is being used.</summary>
    private void AgainQuietly()
    {
        Forget();
        foreach (var row in _shown.Values)
            row.Update();
        GuessSoon();
        Changed?.Invoke();
    }

    private bool? _saysMore;

    /// <summary>An icon alone is easy to miss, so it has a word beside it where there is room.</summary>
    private void NameMore()
    {
        bool says = View.ActualWidth is 0 or >= 660;
        if (says == _saysMore)
            return;
        _saysMore = says;
        _moreButton.Padding = says ? new Thickness(10, 0, 10, 0) : new Thickness(0);
        _moreButton.Content = says ? WindowParts.Row(8, Parts.Glyph('\uE9E9'), Parts.Words(Parts.T("Options"), wraps: false)) : Parts.Glyph('\uE9E9');
    }

    /// <summary>What it says of the size stands below the name. If it is too long for the room beside the choices, it gets a line of its own.</summary>
    private void PlaceSize()
    {
        if (View.ActualWidth == 0)
            return;
        var all = new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity);
        _guess.Measure(all);
        _choices.Measure(all);
        // The edges of the card, the icon, and the space before the choices.
        bool fits = _guess.TextWrapping == TextWrapping.NoWrap && _guess.DesiredSize.Width <= View.ActualWidth - 26 - 32 - 12 - _choices.DesiredSize.Width;
        if (fits == _titles.Children.Contains(_guess))
            return;
        (fits ? _below : _titles).Children.Remove(_guess);
        (fits ? _titles : _below).Children.Add(_guess);
        _below.Visibility = fits ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ToggleMore()
    {
        bool opens = _more.Visibility != Visibility.Visible;
        _more.Visibility = opens ? Visibility.Visible : Visibility.Collapsed;
        _moreButton.Appearance = opens ? Wpf.Ui.Controls.ControlAppearance.Secondary : Wpf.Ui.Controls.ControlAppearance.Transparent;
        AutomationProperties.SetName(_moreButton, Parts.T(opens ? "Fewer options" : "More options"));
        _moreButton.ToolTip = Parts.T(opens ? "Fewer options" : "More options");
    }

    internal void OpenMore()
    {
        if (_more.Visibility != Visibility.Visible)
            ToggleMore();
    }

    // More options

    private StackPanel? MoreOptions()
    {
        WrapPanel fields = new(), ticks = new();
        bool hasLimit = AsksSize || _chosen.Way == Preset.Discord.Name;
        bool copies = _chosen.Way == Preset.AsIs.Name;
        bool picture = Target.Kind == Kind.Picture || Target == Formats.Pdf && Kind == Kind.Picture;
        if (Items.Count > 1 && (Kind == Kind.Picture && Target == Formats.Pdf || Choices.CanJoin(Kind, Target)))
            Labelled("Files", Parts.Choice("Files", [(Parts.T("One for each"), false, null), (Parts.T("Join into one"), true, (string?)null)], BecomesOne, value =>
            {
                _chosen = _chosen with { Together = value };
                BecomeAlike();
                SetAndShow(_chosen);
            }));
        if (picture && Kind != Kind.Video && Key != "animation" && Target != Formats.Ico)
        {
            Labelled("Longest side, in pixels", Side("Longest side, in pixels"));
            if (!hasLimit && TakesQuality)
                Labelled("Quality, 1 to 100", Number("Quality, 1 to 100", _chosen.Quality, "Automatic", 1, 100, value => _chosen = _chosen with { Quality = value }));
        }

        bool isGif = Kind == Kind.Video && Target == Formats.Gif;
        var (usualHeight, usualFps) = Media.UsualGif(Options());
        if ((Target.Kind == Kind.Video || Kind == Kind.Video && Target.Kind == Kind.Picture || Key == "animation" && Target != Formats.Jpg && Target != Formats.Png) && !copies)
        {
            string[] heights = ["2160", "1440", "1080", "720", "480", "360", "50%"];
            string? own = _chosen.Side is { } side && !heights.Contains(side) ? side : null;
            Labelled("Picture height", Parts.Choice("Picture height", [(isGif ? $"{Parts.T("Automatic")} ({usualHeight}p)" : Parts.T("As it is"), (string?)null, null), .. heights.Append(own).OfType<string>().Select(height => (height.EndsWith('%') ? height : height + "p", (string?)height, (string?)null))], _chosen.Side, value => Set(_chosen with { Side = value }), 120));
        }

        if ((Target.Kind == Kind.Video || Kind == Kind.Video && Target == Formats.Gif || Key == "animation" && Target != Formats.Jpg && Target != Formats.Png) && !copies)
        {
            double[] rates = Target == Formats.Gif ? [30, 20, 15, 10] : [60, 50, 30, 25, 24, 15];
            Labelled("Frames per second", Parts.Choice("Frames per second", [(isGif ? $"{Parts.T("Automatic")} ({usualFps})" : Parts.T("As it is"), (double?)null, null), .. rates.Select(rate => (rate.ToString(CultureInfo.CurrentCulture), (double?)rate, (string?)null))], _chosen.Fps, value => Set(_chosen with { Fps = value }), 120));
        }

        if (Target.Kind == Kind.Video && !copies)
        {
            (string, VideoCodec, string?)[] codecs = Target == Formats.WebM
                ? [(Parts.T("Automatic"), VideoCodec.Auto, null), ("VP9", VideoCodec.Vp9, null), ("AV1", VideoCodec.Av1, Parts.T("Smaller files, but takes much longer."))]
                : [(Parts.T("Automatic"), VideoCodec.Auto, null), ("H.264", VideoCodec.H264, Parts.T("Plays everywhere.")), ("H.265", VideoCodec.H265, Parts.T("Smaller files, but some apps and older devices can't play it.")), ("AV1", VideoCodec.Av1, Parts.T("Smaller files, but takes much longer."))];
            Labelled("Video codec", Parts.Choice("Video codec", codecs.Where(codec => Media.CanHold(Target, codec.Item2)), Media.CanHold(Target, _chosen.Codec) ? _chosen.Codec : VideoCodec.Auto, value => Set(_chosen with { Codec = value }), 120));
        }

        if (TakesBitrate && !hasLimit)
        {
            int[] rates = Target == Formats.Opus ? [32, 64, 96, 128, 192, 256] : [64, 96, 128, 160, 192, 256, 320];
            Labelled("Bitrate", Parts.Choice("Bitrate", [(Parts.T("Automatic"), (int?)null, null), .. rates.Select(rate => ($"{rate} kbit/s", (int?)rate, (string?)null))], _chosen.Bitrate, value => Set(_chosen with { Bitrate = value }), 136));
        }

        if (Kind == Kind.Video && Target.Kind == Kind.Video)
            Tick("Remove the sound", _chosen.NoSound, value => _chosen with { NoSound = value });
        if (Kind == Kind.Video && Target.Kind == Kind.Video && !copies)
            Tick("Draw the subtitles in", _chosen.DrawSubtitles, value => _chosen with { DrawSubtitles = value }, "They become part of the picture. They can also come from a file beside the video that has its name.");
        if (Kind is Kind.Video or Kind.Sound && Target.Kind is Kind.Video or Kind.Sound && !copies)
        {
            (string, int, string?)[] volumes = [(Parts.T("As it is"), 0, null), (Parts.T("Evened out"), -1, Parts.T("As loud as music and films on the internet.")), (Parts.T("Louder"), 6, "+6 dB"), (Parts.T("Much louder"), 12, "+12 dB")];
            Labelled("Volume", Parts.Choice("Volume", volumes, _chosen.EvenVolume ? -1 : _chosen.Louder, value => Set(_chosen with { EvenVolume = value < 0, Louder = Math.Max(0, value) }), 136));
        }

        if ((Kind == Kind.Picture && Key != "animation" && picture && Target != Formats.Pdf) || (Kind == Kind.Video && Target.Kind == Kind.Video))
            Tick("Remove the location", _chosen.RemoveLocation ?? Preferences.Current.RemoveLocation, value => _chosen with { RemoveLocation = value }, "Where it was taken.", changesWays: Kind == Kind.Picture);
        if ((Kind == Kind.Picture && Key != "animation" && picture && Target != Formats.Pdf) || Kind is Kind.Video or Kind.Sound && Target.Kind is Kind.Video or Kind.Sound)
            Tick("Remove all details", _chosen.RemoveDetails, value => _chosen with { RemoveDetails = value }, Kind == Kind.Sound ? "Title, artist, cover, and everything else that is written into the file." : "Camera, date, location, author, and everything else that is written into the file.", changesWays: Kind == Kind.Picture);
        Labelled("Names", Names());
        // What the marks mean is only for who is about to type them.
        var marks = Parts.Words(Parts.T(MarksOfNames), Sizes.SmallText, quiet: true);
        marks.Margin = new Thickness(0, 0, 0, 8);
        marks.Visibility = _ownPattern is null ? Visibility.Collapsed : Visibility.Visible;
        _names!.GotKeyboardFocus += (_, _) => marks.Visibility = Visibility.Visible;
        _names.TextChanged += (_, _) => marks.Visibility = Visibility.Visible;
        var all = new StackPanel { Children = { fields, marks } };
        if (ticks.Children.Count > 0)
            all.Children.Add(ticks);
        return all;

        void Labelled(string label, FrameworkElement control)
        {
            var text = Parts.Words(Parts.T(label), Sizes.SmallText, quiet: true, wraps: false);
            text.Margin = new Thickness(0, 0, 0, 4);
            control.HorizontalAlignment = System.Windows.HorizontalAlignment.Left; // the words above can be longer
            fields.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 16, 8), Children = { text, control } });
        }

        void Tick(string label, bool on, Func<bool, Choices> changed, string? tip = null, bool changesWays = false)
        {
            var box = new System.Windows.Controls.CheckBox { Content = Parts.T(label), IsChecked = on, FontSize = Sizes.Text, Margin = new Thickness(0, 0, 16, 4), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip is null ? null : Parts.T(tip) };
#if WINDOWS
            box.Margin = new Thickness(-11, 0, 4, 4); // it has that much room around it already
#endif
            box.Checked += (_, _) => Change(true);
            box.Unchecked += (_, _) => Change(false);
            ticks.Children.Add(box);

            void Change(bool on)
            {
                if (!changesWays || !IsAgain)
                {
                    Set(changed(on));
                    return;
                }

                _chosen = changed(on);
                Fit();
                SetAndShow(_chosen);
            }
        }
    }

    private void Set(Choices chosen)
    {
        _chosen = chosen with { Name = null };
        if (!Ways().Any(way => way.Name == _chosen.Way))
            Fit();
        ShowWays();
        AgainQuietly();
    }

    /// <summary>This changes what else there is to choose.</summary>
    private void SetAndShow(Choices chosen)
    {
        _chosen = chosen with { Name = null };
        View.Dispatcher.BeginInvoke(Again);
    }

    private Wpf.Ui.Controls.TextBox Field(string name, string text, string hint, double width, Func<string, bool> changed, string help)
    {
        var box = new Wpf.Ui.Controls.TextBox { Text = text, PlaceholderText = hint, Width = width, Height = Sizes.ControlHeight, Padding = new Thickness(10, 4, 10, 4), ClearButtonEnabled = false, MaxLength = 12, FontSize = Sizes.Text, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, Parts.T(name));
        AutomationProperties.SetHelpText(box, help);
        box.ToolTip = help;
        box.TextChanged += (_, _) =>
        {
            // Until it makes sense, nothing can be converted, so it has to be easy to see where that comes from.
            if (changed(box.Text))
                box.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
            else
                box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "SystemFillColorCriticalBrush");
            Set(_chosen);
        };
        return box;
    }

    private Wpf.Ui.Controls.TextBox Side(string name) => Field(name, _chosen.Side is { } side ? side.EndsWith('%') ? side : side + " px" : "", Parts.T("As it is"), 136, text =>
    {
        text = text.Replace("px", "", StringComparison.OrdinalIgnoreCase).Trim();
        int? pixels = null;
        double? share = null;
        bool isRight = text.Length == 0 || Choices.TryReadSide(text, out pixels, out share);
        if (isRight)
            _wrong.Remove(name);
        else
            _wrong[name] = Parts.T("The longest side is 16 to 30,000 pixels, or a share such as 50%.");
        _chosen = _chosen with { Side = !isRight ? null : pixels is not null ? $"{pixels}" : share is not null ? $"{share * 100:0}%" : null };
        return isRight;
    }, Parts.T("In pixels, or a share such as 50%."));

    private const string MarksOfNames = "{name} is the name of the original, {number} counts, and {date} is when it was taken, or else last changed.";
    private Wpf.Ui.Controls.TextBox? _names;
    private string? _usualPattern = Preferences.Current.NamePattern, _ownPattern;

    /// <summary>What new files are called. This is only for these files. The one in the settings is for all.</summary>
    private Wpf.Ui.Controls.TextBox Names()
    {
        string help = Parts.T(MarksOfNames);
        var box = _names = new Wpf.Ui.Controls.TextBox { Text = _ownPattern ?? "", PlaceholderText = _usualPattern ?? "{name}", Width = 176, Height = Sizes.ControlHeight, Padding = new Thickness(10, 4, 10, 4), ClearButtonEnabled = false, MaxLength = 80, FontSize = Sizes.Text, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = help };
        AutomationProperties.SetName(box, Parts.T("Names"));
        AutomationProperties.SetHelpText(box, help);
        box.TextChanged += (_, _) =>
        {
            string pattern = box.Text.Trim();
            if (Engine.Names.Check(pattern) is { } wrong)
            {
                _wrong["Names"] = Parts.T(wrong);
                box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "SystemFillColorCriticalBrush");
                AgainQuietly();
                return;
            }

            box.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
            if (_wrong.Remove("Names"))
                AgainQuietly();
            string? now = pattern.Length == 0 ? null : pattern;
            if (now == _ownPattern)
                return;
            _ownPattern = now;
            AgainQuietly();
        };
        return box;
    }

    /// <summary>They were changed in the settings.</summary>
    /// <param name="keepsDone">They were changed while these were converted, so what is done stays done.</param>
    public void FollowNames(bool keepsDone = false)
    {
        if (_usualPattern == Preferences.Current.NamePattern)
            return;
        _usualPattern = Preferences.Current.NamePattern;
        if (_names is not null)
            _names.PlaceholderText = _usualPattern ?? "{name}";
        if (_ownPattern is null && !keepsDone)
            AgainQuietly();
    }

    private int _before, _all;

    /// <summary>Files are counted through all lists, unless a list has names of its own.</summary>
    public void FollowPlace(int before, int all)
    {
        if ((before, all) == (_before, _all))
            return;
        (_before, _all) = (before, all);
        if (_ownPattern is null && _usualPattern?.Contains("{n", StringComparison.OrdinalIgnoreCase) == true && !_isLocked)
            GuessSoon();
    }

    private (int Number, int Count) Counted => _ownPattern is null ? (_before + 1, Math.Max(_all, Items.Count)) : (1, Items.Count);

    /// <summary>The setting for all lists was changed. What is done and is not like that has to be done again, or it looks as if it was.</summary>
    public void FollowLocation()
    {
        if (_chosen.RemoveLocation is not null || Kind is not (Kind.Picture or Kind.Video))
            return;
        foreach (var item in Items.Where(item => item.Job is { State: State.Done or State.Skipped, IsPart: false, Target.Kind: Kind.Picture or Kind.Video } job && job.Options.RemoveLocation != Preferences.Current.RemoveLocation))
            item.Job = null;
    }

    /// <summary>No locations anymore, from now on: also not in what waits, if nothing else was chosen for these files.</summary>
    public void RemoveLocationsFromNow()
    {
        if (_chosen.RemoveLocation is null)
            Items.ForEach(item => item.Job?.RemoveLocation());
    }

    /// <summary>What was typed and makes no sense, and what would.</summary>
    private readonly Dictionary<string, string> _wrong = [];

    private Wpf.Ui.Controls.TextBox Number(string name, int? value, string hint, int least, int most, Action<int?> changed)
    {
        string right = Parts.T("A number from {0} to {1}.", least.ToString("N0", CultureInfo.CurrentCulture), most.ToString("N0", CultureInfo.CurrentCulture));
        return Field(name, value?.ToString(CultureInfo.CurrentCulture) ?? "", Parts.T(hint), 136, text =>
        {
            int? number = int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out int typed) && typed >= least && typed <= most ? typed : null;
            if (number is null && text.Trim().Length > 0)
                _wrong[name] = right;
            else
                _wrong.Remove(name);
            changed(number);
            return !_wrong.ContainsKey(name);
        }, right);
    }

    /// <summary>Whether everything that was typed makes sense.</summary>
    public bool IsReady => _wrong.Count == 0 && _chosen.IsRight;

    /// <summary>What was chosen, for the engine.</summary>
    public Options Options() => OptionsFor(Target) with { OnePdf = BecomesOne, Join = BecomesOne && Choices.CanJoin(Kind, Target), Group = Key };

    private Options OptionsFor(Format target) => (target == Target ? _chosen : _chosen with { To = target.Id }).ToOptions(Preferences.Current, Kind, IsAgain) with { NamePattern = _ownPattern ?? Preferences.Current.NamePattern };

    /// <summary>
    /// What is chosen once the editor is closed. Who turns a photo or takes out pages wants it to look the same, so unless
    /// something was chosen, that is another way than the one for only getting smaller. The editor has to say the size of that.
    /// </summary>
    private Options OptionsInEditor(FileItem item, Format target, bool isEdited)
    {
        if (_wayWasChosen || Items.Count > 1 && target != Target)
            return OptionsFor(target);
        bool isAgain = Items.TrueForAll(one => one.Source.Format == target);
        var way = Ways(target, isAgain, isEdited || Items.Exists(one => one != item && one.Edit != Edit.None), isEdited && Items.TrueForAll(one => one == item || IsEdited(one))).FirstOrDefault();
        return (_chosen with { To = target.Id, Way = way?.Name }).ToOptions(Preferences.Current, Kind, isAgain) with { NamePattern = _ownPattern ?? Preferences.Current.NamePattern };
    }

    /// <summary>What this file becomes, and how.</summary>
    /// <param name="number">Which one of all files it is.</param>
    /// <param name="count">How many there are.</param>
    public Job JobFor(FileItem item, int number, int count = 1)
    {
        if (_ownPattern is not null)
            (number, count) = (Items.IndexOf(item) + 1, Items.Count); // they are counted by themselves, like their names
        var target = item.Target ?? Target;
        var options = target == Target ? Options() : OptionsFor(target) with { OnePdf = false, Join = false };
        return new Job(item.Source, target, options with { Edit = item.EditFor(target), Pages = item.Pages, Number = number, Count = count });
    }

    /// <summary>The same as commands for a script: one for all of them, and one for each that someone changed.</summary>
    public IEnumerable<string> AsCommands()
    {
        var own = Items.Where(item => item.EditFor(item.Target ?? Target) != Edit.None || item.Pages is not null || item.Target is not null && item.Target != Target).ToList();
        if (BecomesOne && own.Count > 0)
        {
            yield return "# Changes of single files are not in here, because this command has the same for all of them.";
            own.Clear();
        }

        if (own.Count < Items.Count)
            yield return Commands.Write([.. Items.Except(own).Select(item => item.Source)], Target, Options(), Preferences.Current);
        foreach (var item in own)
        {
            var job = JobFor(item, 1);
            yield return Commands.Write([item.Source], job.Target, job.Options with { OnePdf = true, Join = false }, Preferences.Current);
        }
    }

    private static bool CanEdit(FileItem item) => item.Source.Format.Kind is Kind.Picture or Kind.Video or Kind.Sound || item.Source.Format == Formats.Pdf;

    private void Open(FileItem item)
    {
        var window = new EditWindow(item, Formats.TargetsOf(item.Source), item.Target is null || Formats.TargetsOf(item.Source).Contains(Target) ? Target : item.Target, (target, isEdited) => OptionsInEditor(item, target, isEdited)) { Owner = Window.GetWindow(View) };
        Close(); // the window says how large it gets, and needs the computer for itself
        window.ShowDialog();
        if (!window.IsDone)
        {
            GuessSoon();
            return;
        }

        (item.Edit, item.Moment, item.Pages, item.Target, item.Job) = (window.Edit, window.Moment, window.Pages, window.OwnTarget, null);
        if (!TakeOver())
            Fit();
        ShowChoices();
        ShowRows();
        Changed?.Invoke();
    }

    /// <summary>Files that become one do so in the order of the list.</summary>
    private void Move(FileItem item, int by)
    {
        int from = Items.IndexOf(item), to = from + by;
        if (_isLocked || to < 0 || to >= Items.Count)
            return;
        (Items[from], Items[to]) = (Items[to], Items[from]);
        Again();
    }

    /// <summary>"Same quality" of a PNG is not there for a WebP, and then it has to be seen what it gets instead.</summary>
    private string? OwnWay(Format target)
    {
        var ways = Preset.For(Kind, target);
        return ways.Count == 0 || ways.Any(way => way.Name == _chosen.Way) ? null : Parts.T(ways[0].Name);
    }

    internal void ChooseTarget(FileItem item, Format target)
    {
        // What is being converted, or waits for it, stays as it was. The list is grey then, but not every program looks for that.
        if (_isLocked)
        {
            if (_shown.TryGetValue(item, out var shown))
                shown.Update();
            return;
        }

        item.Target = target == Target ? null : target;
        item.Job = null;
        if (_shown.TryGetValue(item, out var row))
            row.Update();
        GuessSoon();
        Changed?.Invoke();
    }

    // How large it will be

    /// <summary>Begins to find out how large all of them will be together, once nothing has changed for a moment.</summary>
    private void GuessSoon()
    {
        _guessing.Cancel();
        _soon.Stop();
        _details = "";
        SaySize(ByteSize.Show(Items.Sum(item => item.Source.Size)));
        foreach (var item in Items.Where(item => item.Ahead is not null))
            Know(item, null);
        // What is wrong has to be there completely.
        _guess.TextWrapping = IsReady ? TextWrapping.NoWrap : TextWrapping.Wrap;
        _guess.SetResourceReference(TextBlock.ForegroundProperty, IsReady ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");
        if (IsNext)
            _guess.Text = Parts.T("Press Convert once the others are done.");
        else if (!IsReady)
            _guess.Text = _wrong.Count > 0 ? string.Join(" ", _wrong.Values) : Parts.T("Type a size, for example 10 MB or 500 KB.");
        else if (!_isLocked)
            _soon.Start();
        PlaceSize();
    }

    private string _saidSize = "", _details = "";

    /// <summary>Tells before the work what someone would otherwise find out after it.</summary>
    private void Know(FileItem item, Message? ahead)
    {
        item.Ahead = ahead;
        if (_shown.TryGetValue(item, out var row))
            row.Update();
    }

    /// <summary>How large pictures and videos really become, which is not always what was asked for.</summary>
    internal static string Describe(Guess guess) => (guess.Pixels is { } size ? $" · {size.Width} × {size.Height}" : "") + (guess.Fps is { } fps ? $" · {fps.ToString("0.##", CultureInfo.CurrentCulture)} fps" : "");

    private string Describe(List<Guess> guesses, bool isAll)
    {
        if (guesses.Count == 0)
            return "";
        if (isAll && guesses.TrueForAll(guess => (guess.Pixels, guess.Fps) == (guesses[0].Pixels, guesses[0].Fps)))
            return Describe(guesses[0]);
        // They are not all alike, so it says what is true for each.
        if (_chosen.Side is not { } side || AsksSize || !guesses.Exists(guess => guess is { Pixels: not null, KeepsPixels: false }))
            return "";
        return " · " + (side.EndsWith('%') ? side : Parts.T("{0} at most", Kind == Kind.Video ? side + "p" : side + " px"));
    }


    /// <summary>How large they are, and how they are called if that is not like the originals.</summary>
    private void SaySize(string text)
    {
        _saidSize = text;
        text += _details;
        string? pattern = _ownPattern ?? _usualPattern;
        bool isDated = pattern?.Contains("{date}", StringComparison.OrdinalIgnoreCase) == true;
        string? names = _found is { } known && known.Pattern == pattern && known.Of == ToName()[0].Source.Path ? known.Names : pattern is null || isDated ? pattern : NamesBy(pattern);
        _guess.Text = names is null ? text : $"{text} · {names}";
        PlaceSize();
    }

    private (string? Pattern, string Of, string Names)? _found;

    /// <summary>Those that are still to be made: the names of the others are there to be seen.</summary>
    private List<FileItem> ToName() => !BecomesOne && Items.FindAll(item => item.State is not (State.Done or State.Skipped)) is { Count: > 0 } some ? some : Items;

    /// <summary>What the first of them will be called, and the others if that is not clear from it.</summary>
    private string NamesBy(string pattern)
    {
        string first = Engine.Names.First(pattern, ToName()[0].Source, Counted.Count, Counted.Number + Items.IndexOf(ToName()[0]));
        bool isAlike = ToName().Count > 1 && !BecomesOne && !pattern.Contains("{n", StringComparison.OrdinalIgnoreCase) && !pattern.Contains("{date}", StringComparison.OrdinalIgnoreCase);
        return !isAlike ? first : $"{first}, {first} (2)" + (ToName().Count > 2 ? ", …" : "");
    }

    /// <summary>The date is in the file, and a name may be taken already. To find that out takes a moment.</summary>
    private async Task FindNamesAsync()
    {
        _found = null;
        string? pattern = _ownPattern ?? _usualPattern;
        var named = ToName();
        var first = named[0].Source;
        int count = named.Count;
        if (pattern is null && !BecomesOne)
            return;
        var jobs = named.Select(item => JobFor(item, Counted.Number + Items.IndexOf(item), Counted.Count)).ToList();
        if (pattern is null || BecomesOne)
        {
            _found = (pattern, first.Path, await Task.Run(() => Conversion.NameOfAll(jobs)) + Target.Extension);
            return;
        }

        var names = await Task.Run(() => Conversion.NamesOf(jobs));
        string name = names[jobs[0]];
        // Each has its own from the pattern, unless something else is called like that already.
        bool isClear = count == 1 || pattern.Contains("{n", StringComparison.OrdinalIgnoreCase) || !WithoutNumber(name).Equals(WithoutNumber(names[jobs[1]]), StringComparison.OrdinalIgnoreCase);
        _found = (pattern, first.Path, isClear ? name : $"{name}, {names[jobs[1]]}" + (count > 2 ? ", …" : ""));
    }

    /// <summary>"Trip" of "Trip (2)".</summary>
    private static string WithoutNumber(string name) => name.EndsWith(')') && name.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var at ? name[..at] : name;

    /// <summary>It came while others are converted, so it has to wait.</summary>
    public bool IsNext
    {
        get => _isNext;
        set
        {
            if (_isNext == value)
                return;
            _isNext = value;
            GuessSoon();
        }
    }

    /// <summary>A few of them are converted for it, and thrown away.</summary>
    private async Task GuessAsync()
    {
        var guessing = _guessing = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _isGuessing = true;
        long all = Items.Sum(item => item.Source.Size);
        SaySize($"{ByteSize.Show(all)} → …");
        _details = "";
        bool takesPictures = EditWindow.IsMoment(Items[0].Source, Target);
        const int Most = 5;
        List<FileItem> some = [], made = [.. Items];
        try
        {
            await FindNamesAsync();
            guessing.Token.ThrowIfCancellationRequested();
            SaySize($"{ByteSize.Show(all)} → …");
            if (Target.Kind is Kind.Video or Kind.Sound && BecomesOne)
            {
                var jobs = Items.ToDictionary(item => JobFor(item, 1));
                var (guess, problems) = await Preview.JoinedAsync([.. jobs.Keys], guessing.Token);
                guessing.Token.ThrowIfCancellationRequested();
                foreach (var (job, reason) in problems)
                    Know(jobs[job], reason);
                if (guess is not { } joined)
                    return;
                if (joined.Problem is { } problem)
                {
                    Know(Items[0], problem);
                    return;
                }

                _details = Describe(joined);
                SaySize(Parts.T("{0} → about {1}", ByteSize.Show(all), ByteSize.Show(joined.Bytes)));
                return;
            }

            // What has the format already stays as it is, and that is better known before.
            var same = Items.Select((item, i) => (Item: item, Job: JobFor(item, Counted.Number + i, Counted.Count))).Where(one => one.Item.Source.Format == one.Job.Target || one.Job.Options.SkipExisting).ToList();
            var left = await Task.Run(() => same.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(one => (one.Item, Why: Conversion.WhyLeft(one.Job))).Where(one => one.Why is not null).ToList());
            guessing.Token.ThrowIfCancellationRequested();
            foreach (var (item, why) in left)
                Know(item, why);
            made = [.. Items.Except(left.Select(one => one.Item))];
            if (made.Count == 0)
            {
                SaySize(ByteSize.Show(all));
                return;
            }

            some = made.Count <= Most ? [.. made] : [.. Enumerable.Range(0, Most).Select(i => made[i * (made.Count - 1) / (Most - 1)])];
            long stays = left.Sum(one => one.Item.Source.Size), before = 0, after = 0;
            bool isExact = some.Count == made.Count;
            var began = System.Diagnostics.Stopwatch.StartNew();
            List<Guess> guesses = [];
            List<(FileItem Item, Guess Guess)> sizes = [];
            foreach (var item in some.ToList())
            {
                // Videos differ a lot, so it is worth to look at more than one, but not to wait for it.
                if (sizes.Count > 1 && began.Elapsed > TimeSpan.FromSeconds(9))
                {
                    isExact = false;
                    some.RemoveRange(some.IndexOf(item), some.Count - some.IndexOf(item));
                    break;
                }

                var job = JobFor(item, 1);
                // The size that it may have is for all of them together.
                if (await Preview.SizeAsync(job.Source, job.Target, job.IsPart ? job.Options with { MaxBytes = null } : job.Options, guessing.Token) is not { } guess)
                    continue;
                guessing.Token.ThrowIfCancellationRequested();
                // What is said of one alone is not true for a part of something.
                Know(item, guess.Problem ?? (job.IsPart ? null : guess.Note));
                if (guess.Problem is not null)
                    continue;
                guesses.Add(guess);
                sizes.Add((item, guess));
                isExact &= guess.IsExact && !job.IsPart;
                (before, after) = (before + job.Source.Size, after + guess.Bytes);
            }

            guessing.Token.ThrowIfCancellationRequested();
            if (before == 0)
                return;
            _details = Describe(guesses, some.Count == Items.Count && left.Count == 0);
            // One picture of a long video is not larger than one of a short video.
            double whole = stays + (takesPictures ? (double)after / guesses.Count * made.Count : (double)after / before * (all - stays));
            if (BecomesOne && Options().MaxBytes is { } limit)
                whole = Math.Min(whole, limit);
            string then = ByteSize.Show((long)whole);
            // What only some of them lose for the limit can't stand above all.
            if (_details.Length == 0 && AsksSize)
                foreach (var (item, guess) in sizes.Where(size => size.Guess is { Pixels: not null, Note: null }))
                    Know(item, Describe(guess).TrimStart(' ', '·'));
            SaySize(isExact && before == all - stays ? $"{ByteSize.Show(all)} → {then}" : Parts.T("{0} → about {1}", ByteSize.Show(all), then));
            // Nobody expects a GIF of a short video to be five times as large.
            if (after > before * 2 && whole > 50_000_000)
                _guess.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
            // What was cut may begin elsewhere, which is worth knowing of more than a few.
            foreach (var item in made.Except(some).Where(item => item.Edit.Start > TimeSpan.Zero).Take(5).ToList())
            {
                var job = JobFor(item, 1);
                var guess = await Preview.SizeAsync(job.Source, job.Target, job.Options, guessing.Token);
                guessing.Token.ThrowIfCancellationRequested();
                Know(item, guess?.Problem ?? guess?.Note);
            }
        }
        catch (OperationCanceledException) { } // something else was chosen, or it takes too long to be worth it
        finally
        {
            if (guessing == _guessing)
            {
                _isGuessing = false;
                if (_saidSize.EndsWith('…'))
                    SaySize(ByteSize.Show(all));
            }
        }
    }

    /// <summary>For tests: whether the size that is shown is not the last one.</summary>
    internal bool IsGuessing => _soon.IsEnabled || _isGuessing;

    /// <summary>It is not shown anymore.</summary>
    public void Close()
    {
        _soon.Stop();
        _guessing.Cancel();
    }

    // The list

    private void ShowRows()
    {
        Parts.KeepFocus(_rows, MakeRows);
        GuessSoon();
    }

    private void MakeRows()
    {
        _rows.Children.Clear();
        _shown.Clear();
        foreach (var item in Items.Take(_room))
        {
            var row = new FileRow(item, new RowActions(Remove, CanEdit(item) ? Open : null, Items.Count > 1 && !BecomesOne ? Formats.TargetsOf(item.Source) : [], () => Target, ChooseTarget, BecomesOne ? Move : null) { Place = Items.IndexOf(item) + 1, IsLast = item == Items[^1], Way = OwnWay }) { IsLocked = _isLocked };
            _shown.Add(item, row);
            _rows.Children.Add(row.View);
        }

        RowsChanged?.Invoke();

        if (Items.Count <= _room)
            return;
        var rest = WindowParts.Answer(Parts.T("Show more ({0})", (Items.Count - _room).ToString("N0", CultureInfo.CurrentCulture)), () => { _room += RowsAtOnce; ShowRows(); });
        rest.Margin = new Thickness(0, 4, 0, 8);
        rest.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _rows.Children.Add(rest);
    }

    /// <summary>How long the slowest of them still takes.</summary>
    public TimeSpan? LongestLeft => _shown.Values.Max(row => row.Left);

    /// <summary>The rows that are there, from the top.</summary>
    public IEnumerable<(FileItem, FrameworkElement)> Rows => _shown.Select(row => (row.Key, (FrameworkElement)row.Value.View));

    /// <summary>Brings the rows up to date. Only those that changed cost anything.</summary>
    /// <param name="seconds">How long files are being converted.</param>
    public void Update(double seconds = 0)
    {
        foreach (var row in _shown.Values)
            row.Update(seconds);
    }

    /// <summary>While they are converted, nothing can be changed.</summary>
    public void Lock(bool locked)
    {
        _isLocked = locked;
        if (locked)
            Close();
        _choices.IsEnabled = _more.IsEnabled = !locked;
        _moreButton.Visibility = locked ? Visibility.Hidden : Visibility.Visible;
        foreach (var row in _shown.Values)
            row.IsLocked = locked;
    }

    /// <summary>What did not work is what someone has to see.</summary>
    /// <returns>Whether there is one.</returns>
    public bool ShowFailedFirst()
    {
        if (!Items.Exists(item => item.State == State.Failed))
            return false;
        var sorted = Items.OrderBy(item => item.State == State.Failed ? 0 : 1).ToList();
        Items.Clear();
        Items.AddRange(sorted);
        ShowRows();
        return true;
    }
}
