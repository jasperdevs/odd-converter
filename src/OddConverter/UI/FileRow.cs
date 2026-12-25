using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OddConverter.Engine;
using OddConverter.Services;
using OddSnap.Services;
using Button = Wpf.Ui.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ProgressBar = System.Windows.Controls.ProgressBar;
using Message = OddConverter.Engine.Message;
using TextBlock = System.Windows.Controls.TextBlock;

namespace OddConverter.UI;

/// <summary>One file in the list: its name, its size, how it is going, and what went wrong.</summary>
internal sealed class FileRow
{
    private readonly FileItem _item;
    private readonly TextBlock _mark = Parts.Glyph(' ', Sizes.TextIcon), _size = Parts.Words("", quiet: true, wraps: false), _about = Parts.Words("", Sizes.SmallText, quiet: true);
    private readonly Button _remove, _show;
    private readonly StackPanel _texts;
    private ProgressBar? _progress;
    private State? _shownState;
    private double _shownProgress = -1;

    public FileRow(FileItem item, Action<FileItem> remove)
    {
        _item = item;
        var name = Parts.Words(item.Source.Name, wraps: false);
        name.ToolTip = item.Source.Path;
        Parts.KeepOrder(name);
        Parts.KeepOrder(_size);
        _about.Margin = new Thickness(0, 2, 0, 0);
        _texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4), Children = { name } };
        _remove = Parts.IconButton('\uE711', "Remove from the list", () => remove(item));
        _show = Parts.IconButton('\uE838', "Show in folder", () => Opener.Show(item.Job!.Files[0]));
        // With many of them, the name says which one it is.
        AutomationProperties.SetHelpText(_remove, item.Source.Name);
        AutomationProperties.SetHelpText(_show, item.Source.Name);

        var line = new Grid { MinHeight = 40 };
        foreach (var width in (GridLength[])[new(28), new(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto])
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        _mark.HorizontalAlignment = HorizontalAlignment.Left;
        _size.Margin = new Thickness(0, 0, 8, 0);
        var buttons = new Grid { Children = { _remove, _show } };
        UIElement[] parts = [_mark, _texts, _size, buttons];
        for (int column = 0; column < parts.Length; column++)
        {
            Grid.SetColumn(parts[column], column);
            line.Children.Add(parts[column]);
        }

        View = new Border { Child = line, BorderThickness = new Thickness(0, 1, 0, 0) };
        View.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Update();
    }

    public Border View { get; }

    /// <summary>Nothing can be taken out while files are converted.</summary>
    public bool IsLocked
    {
        set => _remove.Opacity = (_remove.IsEnabled = !value) ? 1 : 0;
    }

    public void Update()
    {
        var job = _item.Job;
        var state = _item.State;
        if (state == _shownState && (state != State.Working || Math.Abs(job!.Progress - _shownProgress) < 0.005))
            return;
        bool isNew = state != _shownState;
        _shownState = state;
        _shownProgress = job?.Progress ?? 0;

        _size.Text = state switch
        {
            State.Working => $"{(int)(_shownProgress * 100)}%",
            State.Done when job!.Files.Count > 1 => Parts.T("{0} files", job.Files.Count),
            State.Done when job is { ResultSize: > 0, IsPageOfOnePdf: false } => $"{ByteSize.Show(_item.Source.Size)} → {ByteSize.Show(job.ResultSize)}",
            _ => ByteSize.Show(_item.Source.Size),
        };
        if (_progress is not null)
            _progress.Value = _shownProgress * 100;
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

        var message = state is State.Done or State.Failed or State.Skipped ? job!.Message : null;
        _texts.Children.Remove(_about);
        if (message is not null)
        {
            _about.Text = Parts.T(message);
            _texts.Children.Add(_about);
        }

        if (state == State.Working && _progress is null)
        {
            _progress = new ProgressBar { Height = 4, Margin = new Thickness(0, 6, 0, 2), Value = _shownProgress * 100 };
            AutomationProperties.SetName(_progress, _item.Source.Name);
            _texts.Children.Add(_progress);
        }
        else if (state != State.Working && _progress is not null)
        {
            _texts.Children.Remove(_progress);
            _progress = null;
        }

        bool done = state == State.Done && job!.Files.Count > 0;
        _show.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        _remove.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
    }
}
