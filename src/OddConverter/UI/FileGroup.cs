using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OddConverter.Engine;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>A file in the window, and how it is going.</summary>
internal sealed class FileItem(Source source)
{
    public Source Source { get; } = source;

    /// <summary>Once it is converted or about to be.</summary>
    public Job? Job { get; set; }

    public State State => Job?.State ?? State.Waiting;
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
    private bool _targetWasChosen, _isLocked;
    private Preset? _preset;
    private string? _chosenPreset;
    private string _size = "10 MB";

    // More options. Null is what OddConverter thinks is best.
    private int? _pixels, _quality, _bitrate;
    private double? _fps;
    private VideoCodec _codec;
    private bool _noSound, _removeDetails, _onePdf = true;
    private bool? _removeLocation;

    public FileGroup(FileItem first)
    {
        Key = KeyOf(first.Source);
        Kind = first.Source.Format.Kind;
        _title = Parts.Words("", wraps: false);
        _title.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level2);
        _moreButton = Parts.IconButton('\uE9E9', "More options", ToggleMore);

        var icon = Parts.Glyph(IconOf(first.Source));
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(_choices, Dock.Right);
        var head = new DockPanel { MinHeight = 48, Children = { icon, _choices, _title } };
        View = Parts.Card(new StackPanel { Children = { head, _more, _rows } }, new Thickness(16, 4, 8, 4));
        View.Margin = new Thickness(0, 0, 0, 12);
        Add([first]);
    }

    public string Key { get; }
    public Kind Kind { get; }
    public Border View { get; }
    public List<FileItem> Items { get; } = [];
    public Format Target { get; private set; } = null!;

    /// <summary>Something was chosen or taken out, so what is done may have to be done again.</summary>
    public event Action? Changed;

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

    private static char IconOf(Source source) => source.Format.Kind switch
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

        ChooseTarget();
        ShowChoices();
        ShowRows();
        Changed?.Invoke();
    }

    /// <summary>Whether all of them have the format already that they get, so that they only become smaller.</summary>
    private bool IsAgain => Items.TrueForAll(item => item.Source.Format == Target);

    /// <summary>What any of them can become, the best for most of them first.</summary>
    private IReadOnlyList<Format> Targets() =>
        [.. Items.GroupBy(item => (item.Source.Format, item.Source.IsAnimated)).OrderByDescending(same => same.Count()).SelectMany(same => Formats.TargetsOf(same.First().Source)).Distinct()];

    private void ChooseTarget()
    {
        var targets = Targets();
        if (_targetWasChosen && targets.Contains(Target))
            return;
        // As the last time, but nobody drops a folder of JPGs to get JPGs unless they say so.
        var last = Preferences.Current.LastTargets.TryGetValue(Key, out var id) ? targets.FirstOrDefault(format => format.Id == id) : null;
        Target = last is not null && !Items.TrueForAll(item => item.Source.Format == last) ? last : targets[0];
        ChoosePreset();
    }

    private IReadOnlyList<Preset> Presets()
    {
        var presets = Preset.For(Kind, Target);
        // The same format again is for getting smaller files.
        return IsAgain && presets.Count > 1 ? [.. presets.OrderBy(preset => preset.Name == "Smaller file" ? 0 : 1)] : presets;
    }

    private void ChoosePreset() => _preset = Presets().FirstOrDefault(preset => preset.Name == _chosenPreset) ?? Presets().FirstOrDefault();

    private void ShowChoices() => Parts.KeepFocus(_choices, MakeChoices);

    private void MakeChoices()
    {
        _wrong.Clear(); // the fields are made anew, or are gone
        _title.Text = $"{Parts.T(Title)} ({Items.Count.ToString("N0", CultureInfo.CurrentCulture)})";
        _choices.Children.Clear();
        var target = Parts.Choice("Convert to", Targets().Select(format => (IsAllOf(format) ? Parts.T("Smaller {0}", format.Name) : format.Name, format, (string?)null)), Target, format =>
        {
            Target = format;
            _targetWasChosen = true;
            ChoosePreset();
            Preferences.Change(preferences => preferences.LastTargets[Key] = format.Id);
            Again();
        }, 112);
        _choices.Children.Add(target);

        if (Presets() is { Count: > 0 } presets)
        {
            var preset = Parts.Choice("Quality and size", presets.Select(preset => (Parts.T(preset.Name), preset.Name, (string?)Parts.T(preset.Note))), _preset!.Name, name =>
            {
                _preset = presets.First(preset => preset.Name == name);
                _chosenPreset = name;
                Again();
            }, 168);
            preset.Margin = new Thickness(8, 0, 0, 0);
            _choices.Children.Add(preset);
        }

        if (_preset is { AsksSize: true })
        {
            var size = Field("Largest size", _size, "10 MB", 80, text => (_size = text, IsRight: ByteSize.Parse(text) is not null).IsRight, Parts.T("For example 10 MB or 500 KB."));
            size.Margin = new Thickness(8, 0, 0, 0);
            _choices.Children.Add(size);
        }

        _more.Children.Clear();
        if (MoreOptions() is { } more)
        {
            _more.Children.Add(more);
            _moreButton.Margin = new Thickness(4, 0, 0, 0);
            _choices.Children.Add(_moreButton);
        }
        else
        {
            _more.Visibility = Visibility.Collapsed;
        }

        bool IsAllOf(Format format) => Items.TrueForAll(item => item.Source.Format == format);
    }

    /// <summary>The same in another language.</summary>
    public void Rebuild()
    {
        ShowChoices();
        ShowRows();
    }

    /// <summary>Something else was chosen, so files that are done can be converted again.</summary>
    private void Again()
    {
        foreach (var item in Items)
            item.Job = null;
        ShowChoices();
        ShowRows();
        Changed?.Invoke();
    }

    /// <summary>A setting below changed. The controls stay, because one of them is being used.</summary>
    private void AgainQuietly()
    {
        foreach (var item in Items)
            item.Job = null;
        foreach (var row in _shown.Values)
            row.Update();
        Changed?.Invoke();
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
        bool hasLimit = _preset is { AsksSize: true } || _preset?.Name == "Small enough for Discord";
        bool copies = _preset?.Name == "Keep as it is";
        bool picture = Target.Kind == Kind.Picture || Target == Formats.Pdf;
        if (picture && Kind != Kind.Video && Key != "animation" && Target != Formats.Ico)
        {
            Labelled("Longest side, in pixels", Number("Longest side, in pixels", _pixels, "As it is", 16, 30_000, value => _pixels = value));
            if (!hasLimit && (Target == Formats.Jpg || Target == Formats.WebP || Target == Formats.Avif || Target == Formats.Jxl))
                Labelled("Quality, 1 to 100", Number("Quality, 1 to 100", _quality, "Automatic", 1, 100, value => _quality = value));
            if (Kind == Kind.Picture && Target == Formats.Pdf && Items.Count > 1)
                Labelled("Pages", Parts.Choice("Pages", [(Parts.T("All in one PDF"), true, null), (Parts.T("A PDF for each"), false, (string?)null)], _onePdf, value => Set(() => _onePdf = value)));
        }

        if ((Target.Kind == Kind.Video || Kind == Kind.Video && Target == Formats.Gif || Key == "animation" && Target != Formats.Jpg && Target != Formats.Png) && !copies)
        {
            int[] heights = [2160, 1440, 1080, 720, 480, 360];
            Labelled("Picture height", Parts.Choice("Picture height", [(Parts.T("As it is"), (int?)null, null), .. heights.Select(height => ($"{height}p", (int?)height, (string?)null))], _pixels, value => Set(() => _pixels = value), 120));
            double[] rates = Target == Formats.Gif ? [30, 20, 15, 10] : [60, 50, 30, 25, 24, 15];
            Labelled("Frames per second", Parts.Choice("Frames per second", [(Parts.T("As it is"), (double?)null, null), .. rates.Select(rate => (rate.ToString(CultureInfo.CurrentCulture), (double?)rate, (string?)null))], _fps, value => Set(() => _fps = value), 120));
        }

        if (Target.Kind == Kind.Video && !copies)
        {
            (string, VideoCodec, string?)[] codecs = Target == Formats.WebM
                ? [(Parts.T("Automatic"), VideoCodec.Auto, null), ("VP9", VideoCodec.Vp9, null), ("AV1", VideoCodec.Av1, Parts.T("Smaller files, but takes much longer."))]
                : [(Parts.T("Automatic"), VideoCodec.Auto, null), ("H.264", VideoCodec.H264, Parts.T("Plays everywhere.")), ("H.265", VideoCodec.H265, Parts.T("Smaller files, but some apps and older devices can't play it.")), ("AV1", VideoCodec.Av1, Parts.T("Smaller files, but takes much longer."))];
            Labelled("Video codec", Parts.Choice("Video codec", codecs.Where(codec => Media.CanHold(Target, codec.Item2)), Media.CanHold(Target, _codec) ? _codec : VideoCodec.Auto, value => Set(() => _codec = value), 120));
        }

        if ((Target == Formats.Mp3 || Target == Formats.M4a || Target == Formats.Ogg || Target == Formats.Opus) && !hasLimit)
        {
            int[] rates = Target == Formats.Opus ? [32, 64, 96, 128, 192, 256] : [64, 96, 128, 160, 192, 256, 320];
            Labelled("Bitrate", Parts.Choice("Bitrate", [(Parts.T("Automatic"), (int?)null, null), .. rates.Select(rate => ($"{rate} kbit/s", (int?)rate, (string?)null))], _bitrate, value => Set(() => _bitrate = value), 136));
        }

        if (Kind == Kind.Video && Target.Kind == Kind.Video)
            Tick("Remove the sound", _noSound, value => _noSound = value);
        if ((Kind == Kind.Picture && Key != "animation" && picture && Target != Formats.Pdf) || (Kind == Kind.Video && Target.Kind == Kind.Video))
            Tick("Remove the location", _removeLocation ?? Preferences.Current.RemoveLocation, value => _removeLocation = value, "Where it was taken.");
        if ((Kind == Kind.Picture && Key != "animation" && picture && Target != Formats.Pdf) || Kind is Kind.Video or Kind.Sound && Target.Kind is Kind.Video or Kind.Sound)
            Tick("Remove all details", _removeDetails, value => _removeDetails = value, Kind == Kind.Sound ? "Title, artist, cover, and everything else that is written into the file." : "Camera, date, location, author, and everything else that is written into the file.");
        var all = new StackPanel();
        foreach (var line in (WrapPanel[])[fields, ticks])
            if (line.Children.Count > 0)
                all.Children.Add(line);
        return all.Children.Count > 0 ? all : null;

        void Labelled(string label, FrameworkElement control)
        {
            var text = Parts.Words(Parts.T(label), Sizes.SmallText, quiet: true, wraps: false);
            text.Margin = new Thickness(0, 0, 0, 4);
            fields.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 16, 8), Children = { text, control } });
        }

        void Tick(string label, bool on, Action<bool> changed, string? tip = null)
        {
            var box = new System.Windows.Controls.CheckBox { Content = Parts.T(label), IsChecked = on, FontSize = Sizes.Text, Margin = new Thickness(0, 0, 16, 4), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip is null ? null : Parts.T(tip) };
#if WINDOWS
            box.Margin = new Thickness(-11, 0, 4, 4); // it has that much room around it already
#endif
            box.Checked += (_, _) => Set(() => changed(true));
            box.Unchecked += (_, _) => Set(() => changed(false));
            ticks.Children.Add(box);
        }
    }

    private void Set(Action change)
    {
        change();
        AgainQuietly();
    }

    private Wpf.Ui.Controls.TextBox Field(string name, string text, string hint, double width, Func<string, bool> changed, string help)
    {
        var box = new Wpf.Ui.Controls.TextBox { Text = text, PlaceholderText = hint, Width = width, Height = Sizes.ControlHeight, Padding = new Thickness(10, 4, 10, 4), ClearButtonEnabled = false, MaxLength = 12, FontSize = Sizes.Text, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, Parts.T(name));
        AutomationProperties.SetHelpText(box, help);
        box.ToolTip = help;
        box.TextChanged += (_, _) => Set(() =>
        {
            // Until it makes sense, nothing can be converted, so it has to be easy to see where that comes from.
            if (changed(box.Text))
                box.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
            else
                box.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "SystemFillColorCriticalBrush");
        });
        return box;
    }

    private readonly HashSet<string> _wrong = [];

    private Wpf.Ui.Controls.TextBox Number(string name, int? value, string hint, int least, int most, Action<int?> changed)
    {
        return Field(name, value?.ToString(CultureInfo.CurrentCulture) ?? "", Parts.T(hint), 136, text =>
        {
            int? number = int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out int typed) && typed >= least && typed <= most ? typed : null;
            if (number is null && text.Trim().Length > 0)
                _wrong.Add(name);
            else
                _wrong.Remove(name);
            changed(number);
            return !_wrong.Contains(name);
        }, Parts.T("A number from {0} to {1}.", least.ToString("N0", CultureInfo.CurrentCulture), most.ToString("N0", CultureInfo.CurrentCulture)));
    }

    /// <summary>Whether everything that was typed makes sense.</summary>
    public bool IsReady => _wrong.Count == 0 && (_preset is not { AsksSize: true } || ByteSize.Parse(_size) is not null);

    /// <summary>What was chosen, for the engine.</summary>
    public Options Options()
    {
        var preferences = Preferences.Current;
        var options = new Options
        {
            Folder = preferences.Folder,
            GraphicsCard = preferences.UseGraphicsCard ? GraphicsCard.Auto : GraphicsCard.Never,
            RemoveLocation = _removeLocation ?? preferences.RemoveLocation,
            RemoveDetails = _removeDetails,
            MaxPixels = _pixels,
            Fps = _fps,
            OnePdf = _onePdf,
            LeaveSame = !IsAgain,
        };
        if (Target.Kind == Kind.Video)
            options = options with { Codec = Media.CanHold(Target, _codec) && (_codec != VideoCodec.Vp9 || Target == Formats.WebM) ? _codec : VideoCodec.Auto, RemoveSound = _noSound };
        if (Target.Kind == Kind.Sound)
            options = options with { SoundBitrate = _bitrate };
        if (Target.Kind == Kind.Picture)
            options = options with { ExactQuality = _quality };
        options = _preset?.Apply(options) ?? options;
        if (_preset is { AsksSize: true })
            options = options with { MaxBytes = ByteSize.Parse(_size) };
        // Keeping it as it is and making it smaller can't both be.
        return options.Goal == VideoGoal.KeepAsIs ? options with { MaxPixels = null, Fps = null, Codec = VideoCodec.Auto } : options;
    }

    // The list

    private void ShowRows() => Parts.KeepFocus(_rows, MakeRows);

    private void MakeRows()
    {
        _rows.Children.Clear();
        _shown.Clear();
        foreach (var item in Items.Take(_room))
        {
            var row = new FileRow(item, Remove) { IsLocked = _isLocked };
            _shown.Add(item, row);
            _rows.Children.Add(row.View);
        }

        if (Items.Count <= _room)
            return;
        var rest = WindowParts.Answer(Parts.T("Show more ({0})", (Items.Count - _room).ToString("N0", CultureInfo.CurrentCulture)), () => { _room += RowsAtOnce; ShowRows(); });
        rest.Margin = new Thickness(0, 4, 0, 8);
        rest.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _rows.Children.Add(rest);
    }

    /// <summary>Brings the rows up to date. Only those that changed cost anything.</summary>
    public void Update()
    {
        foreach (var row in _shown.Values)
            row.Update();
    }

    /// <summary>While they are converted, nothing can be changed.</summary>
    public void Lock(bool locked)
    {
        _isLocked = locked;
        _choices.IsEnabled = _more.IsEnabled = !locked;
        _moreButton.Visibility = locked ? Visibility.Hidden : Visibility.Visible;
        foreach (var row in _shown.Values)
            row.IsLocked = locked;
    }

    /// <summary>What did not work is what someone has to see.</summary>
    public void ShowFailedFirst()
    {
        if (!Items.Exists(item => item.State == State.Failed))
            return;
        var sorted = Items.OrderBy(item => item.State == State.Failed ? 0 : 1).ToList();
        Items.Clear();
        Items.AddRange(sorted);
        ShowRows();
    }
}
