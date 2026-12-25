using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OddConverter.Engine;
using OddConverter.Services;
using OddSnap.Services;
using OddSnap.UI;
using Button = Wpf.Ui.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MenuItem = System.Windows.Controls.MenuItem;
using ProgressBar = System.Windows.Controls.ProgressBar;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>What a row asks its list to do.</summary>
/// <param name="Open">Shows the file by itself. Null when there is nothing to change about it.</param>
/// <param name="Targets">What it could become by itself. Empty when it is the only one, because then the list says it.</param>
/// <param name="Usual">What the others become.</param>
/// <param name="Move">Puts it before or behind the next one. Null when their order makes no difference.</param>
internal sealed record RowActions(Action<FileItem> Remove, Action<FileItem>? Open, IReadOnlyList<Format> Targets, Func<Format> Usual, Action<FileItem, Format> Choose, Action<FileItem, int>? Move)
{
    /// <summary>Which one it is, from 1.</summary>
    public int Place { get; init; }

    public bool IsLast { get; init; }

    /// <summary>How it is made into a format of its own, if that is not what is chosen for the list.</summary>
    public Func<Format, string?>? Way { get; init; }
}

/// <summary>One file in the list: its name, its size, what it becomes, how it is going, and what went wrong.</summary>
internal sealed class FileRow
{
    private readonly FileItem _item;
    private readonly RowActions _does;
    private readonly TextBlock _mark = Parts.Glyph(' ', Sizes.TextIcon), _size = Parts.Words("", quiet: true, wraps: false), _about = Parts.Words("", Sizes.SmallText, quiet: true);
    private readonly TextBlock _becomes = Parts.Words("", quiet: true, wraps: false);
    private readonly Button _remove, _show;
    private readonly Button? _target, _edit;
    private readonly StackPanel? _moves;
    private readonly StackPanel _texts;
    private readonly Border? _small;
    private readonly ProgressBar _progress = new() { Height = 3, Maximum = 1, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 1), Visibility = Visibility.Collapsed };
    private State? _shownState;
    private bool _isLocked;
    private TimeLeft? _left;

    /// <summary>How long this one still takes, if it is being converted and that is known.</summary>
    public TimeSpan? Left { get; private set; }
    private double _began;

    public FileRow(FileItem item, RowActions does)
    {
        (_item, _does) = (item, does);
        var name = Parts.Words(does.Move is null ? item.Source.Name : $"{does.Place}.  {item.Source.Name}", wraps: false);
        name.ToolTip = item.Source.Path;
        Parts.KeepOrder(name);
        Parts.KeepOrder(_size);
        _about.Margin = new Thickness(0, 2, 0, 0);
        _texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 3), Children = { name } };
        AutomationProperties.SetName(_progress, item.Source.Name);
        _remove = Parts.IconButton('\uE711', "Remove from the list", RemoveOrStop);
        _show = Parts.IconButton('\uE838', "Show in folder", () => Opener.Show(item.Job!.Files[0]));
        if (does.Open is { } open)
            _edit = Parts.IconButton('\uE70F', "Preview and edit", () => open(item));
        if (does.Targets.Count > 1)
        {
            _target = Parts.IconButton('\uE70D', "What this file becomes", ChooseTarget);
            _target.Width = double.NaN;
            _target.MinWidth = 72;
            _target.Padding = new Thickness(8, 0, 8, 0);
            _target.Content = WindowParts.Row(6, _becomes, Parts.Glyph('\uE70D', 10, "TextFillColorSecondaryBrush"));
        }

        if (does.Move is { } move)
        {
            var up = Parts.IconButton('\uE70D', "Move up", () => move(item, -1));
            var glyph = (TextBlock)up.Content;
            (glyph.RenderTransformOrigin, glyph.RenderTransform) = (new System.Windows.Point(0.5, 0.5), new System.Windows.Media.ScaleTransform(1, -1));
            var down = Parts.IconButton('\uE70D', "Move down", () => move(item, 1));
            // The first and the last keep the place of theirs, so that all are below each other.
            (up.Opacity, up.IsEnabled) = does.Place == 1 ? (0, false) : (1, true);
            (down.Opacity, down.IsEnabled) = does.IsLast ? (0, false) : (1, true);
            foreach (var button in (Button[])[up, down])
                AutomationProperties.SetHelpText(button, item.Source.Name);
            _moves = WindowParts.Row(0, up, down);
        }

        var line = new Grid { MinHeight = 44 };
        // With many of them, the name says which one it is.
        if (Thumbnails.Has(item.Source))
        {
            _small = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 5, 12, 5), VerticalAlignment = VerticalAlignment.Center };
            _small.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
            var kind = Parts.Glyph(FileGroup.IconOf(item.Source), 14, "TextFillColorTertiaryBrush");
            kind.HorizontalAlignment = HorizontalAlignment.Center;
            _small.Child = kind; // until it is there, or if there is none
            item.SmallCame = ShowSmall;
            ShowSmall();
        }

        UIElement?[] parts = [_mark, _small, _texts, _size, _target ?? (UIElement?)_moves, _edit, new Grid { Children = { _remove, _show } }];
        for (int column = 0; column < parts.Length; column++)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = column switch { 0 => new(28), 2 => new(1, GridUnitType.Star), _ => GridLength.Auto } });
            if (parts[column] is not { } part)
                continue;
            if (part is Button button)
                AutomationProperties.SetHelpText(button, item.Source.Name);
            Grid.SetColumn(part, column);
            line.Children.Add(part);
        }

        AutomationProperties.SetHelpText(_remove, item.Source.Name);
        AutomationProperties.SetHelpText(_show, item.Source.Name);
        _mark.HorizontalAlignment = HorizontalAlignment.Left;
        _size.Margin = new Thickness(0, 0, 8, 0);
        // At the bottom of the row, so that nothing below it moves when it comes and goes.
        Grid.SetColumn(_progress, 2);
        line.Children.Add(_progress);

        View = new Border { Child = line, BorderThickness = new Thickness(0, 1, 0, 0) };
        View.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Update();
    }

    public Border View { get; }

    /// <summary>While files are converted, none can be taken out or changed, but each can be stopped.</summary>
    public bool IsLocked
    {
        set
        {
            _isLocked = value;
            ShowButtons();
        }
    }

    /// <param name="seconds">How long files are being converted, for the time that is left.</param>
    public void Update(double seconds = 0)
    {
        var job = _item.Job;
        var state = _item.State;
        if (state == State.Working)
            ShowWorking(job!, seconds);
        else
            (_left, Left) = (null, null);
        if (state == _shownState && state is not (State.Waiting or State.Working))
            return;
        bool isNew = state != _shownState;
        _shownState = state;
        ShowTarget();
        if (state != State.Working)
        {
            _size.Text = state switch
            {
                State.Done when job!.Files.Count > 1 => Parts.T("{0} files", job.Files.Count),
                State.Done when job is { ResultSize: > 0, IsPart: false } => $"{ByteSize.Show(_item.Source.Size)} → {ByteSize.Show(job.ResultSize)}",
                // What all of them became has its size where the list begins.
                State.Done when job is { ResultSize: > 0, IsPart: true } && _does.Place == 1 => $"{ByteSize.Show(_item.Source.Size)} · {Parts.T("Together {0}", ByteSize.Show(job.ResultSize))}",
                _ => ByteSize.Show(_item.Source.Size),
            };
        }

        string says = state is State.Done or State.Failed or State.Skipped && job!.Message is { } message ? Parts.T(message) : state == State.Stopped ? Parts.T("Stopped") : state == State.Waiting && _item.Ahead is { } ahead ? Parts.T(ahead) : "";
        // A new name has to be seen: who sends a photo without its location must not take the wrong one.
        string? named = state == State.Done && job is { Files: [var file] } && (job.IsPart || System.IO.Path.GetFileNameWithoutExtension(file) != System.IO.Path.GetFileNameWithoutExtension(_item.Source.Path)) ? System.IO.Path.GetFileName(file) : null;
        string? pixels = state == State.Done && job!.Pixels is { } size ? $"{size.Width} × {size.Height}" : null;
        string? without = state != State.Done || job!.IsPart || job.Target.Kind is not (Kind.Picture or Kind.Video) ? null : job.Options.RemoveDetails ? Parts.T("Without details") : job.Options.RemoveLocation ? Parts.T("Without location") : null;
        string about = string.Join(" · ", ((string?[])[named, without, _item.Target is { } other ? _does.Way?.Invoke(other) : null, _item.Changes(_item.Target ?? _does.Usual()), pixels, says]).Where(part => !string.IsNullOrEmpty(part)));
        if (_about.Text != about)
            _about.Text = about;
        if (about.Length > 0 != _texts.Children.Contains(_about))
        {
            if (about.Length > 0)
                _texts.Children.Add(_about);
            else
                _texts.Children.Remove(_about);
        }

        if (!isNew)
            return;
        (_mark.Text, string brush) = state switch
        {
            State.Done => ("\uE73E", "SystemFillColorSuccessBrush"),
            State.Failed => ("\uE7BA", "SystemFillColorCriticalBrush"),
            State.Skipped => ("\uE946", "TextFillColorSecondaryBrush"),
            State.Stopped => ("\uE711", "TextFillColorSecondaryBrush"),
            _ => ("", "TextFillColorSecondaryBrush"),
        };
        _mark.SetResourceReference(TextBlock.ForegroundProperty, brush);
        AutomationProperties.SetName(_mark, state switch { State.Done => Parts.T("Done"), State.Failed => Parts.T("Not converted"), State.Skipped => Parts.T("Left as it is"), State.Stopped => Parts.T("Stopped"), _ => "" });
        _progress.Visibility = state == State.Working ? Visibility.Visible : Visibility.Collapsed;
        ShowButtons();
    }

    private void ShowWorking(Job job, double seconds)
    {
        if (_left is null)
            (_left, _began) = (new TimeLeft(), seconds);
        _progress.Value = job.Progress;
        var left = _left.Add(seconds - _began, job.Progress);
        Left = left;
        // At the beginning of a long video, whole percents would look as if nothing happened.
        string percent = job.Progress < 0.1 && seconds - _began > 3 ? (Math.Floor(job.Progress * 1000) / 1000).ToString("0.0%", System.Globalization.CultureInfo.CurrentCulture) : $"{(int)(job.Progress * 100)}%";
        _size.Text = left is { } time ? $"{percent} · {Parts.T(TimeLeft.Say(time))}" : percent;
    }

    private void ShowSmall()
    {
        if (_item.Small is not { } picture)
            return;
        _small!.Background = new System.Windows.Media.ImageBrush(picture) { Stretch = System.Windows.Media.Stretch.UniformToFill };
        _small.Child = null;
    }

    private void ShowTarget()
    {
        if (_target is null)
            return;
        var usual = _does.Usual();
        var target = _item.Target ?? usual;
        _becomes.Text = target.Name;
        // One that is not like the others is easy to see.
        _becomes.SetResourceReference(TextBlock.ForegroundProperty, target == usual ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        AutomationProperties.SetName(_target, $"{Parts.T("Convert to")}: {target.Name}");
    }

    private void ShowButtons()
    {
        var state = _item.State;
        bool done = state == State.Done && _item.Job!.Files.Count > 0;
        bool stops = _isLocked && state is State.Waiting or State.Working && _item.Job is { IsPart: false };
        _show.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        _remove.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        Turn(_remove, !_isLocked || stops);
        string says = Parts.T(stops ? "Stop only this one" : "Remove from the list");
        _remove.ToolTip = says;
        AutomationProperties.SetName(_remove, says);
        if (_edit is not null)
            Turn(_edit, !_isLocked);
        if (_moves is not null)
            _moves.Visibility = _isLocked ? Visibility.Hidden : Visibility.Visible;
        if (_target is not null)
        {
            // Grey like the lists above. Windows would put a box around it if it was off.
            (_target.IsHitTestVisible, _target.Focusable, _target.Opacity) = (!_isLocked, !_isLocked, _isLocked ? 0.4 : 1);
        }

        // It keeps its place, so that nothing moves.
        static void Turn(Button button, bool on) => button.Opacity = (button.IsEnabled = on) ? 1 : 0;
    }

    private void RemoveOrStop()
    {
        if (_isLocked)
            _item.Job?.Stop();
        else
            _does.Remove(_item);
    }

    private void ChooseTarget()
    {
        var menu = new ContextMenu { PlacementTarget = _target, Placement = PlacementMode.Bottom };
        var now = _item.Target ?? _does.Usual();
        foreach (var format in _does.Targets)
        {
            var one = new MenuItem { Header = format.Name, IsChecked = format == now };
            LocalizationService.SetSkipContentLocalization(one, true);
            one.Click += (_, _) => _does.Choose(_item, format);
            menu.Items.Add(one);
        }

        menu.IsOpen = true;
    }
}
