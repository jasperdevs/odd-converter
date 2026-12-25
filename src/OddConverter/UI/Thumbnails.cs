using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OddConverter.Engine;

namespace OddConverter.UI;

/// <summary>
/// The small pictures in the list. A camera calls its photos DSC_101 to DSC_199, and nobody knows which one is which. Only
/// those that can be seen are made, a few at a time, and none while files are converted.
/// </summary>
internal sealed class Thumbnails : IDisposable
{
    private const int AtOnce = 2, LargestFile = 100_000_000;

    private readonly Func<IEnumerable<(FileItem Item, FrameworkElement Row)>> _rows;
    private readonly Func<bool> _isBusy;
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly CancellationTokenSource _closing = new();
    private readonly HashSet<FileItem> _tried = [];
    private FrameworkElement? _seen;
    private int _working;

    /// <param name="rows">All rows that there are, from the top.</param>
    /// <param name="isBusy">Whether the computer is needed for something else.</param>
    public Thumbnails(Func<IEnumerable<(FileItem, FrameworkElement)>> rows, Func<bool> isBusy)
    {
        (_rows, _isBusy) = (rows, isBusy);
        _soon.Tick += (_, _) =>
        {
            _soon.Stop();
            Next();
        };
    }

    /// <summary>Whether this file has something to show.</summary>
    public static bool Has(Source source) => source.Format.Kind is Kind.Picture or Kind.Video || source.Format == Formats.Pdf;

    /// <summary>The part of the window in which the list can be seen.</summary>
    public void Follow(ScrollViewer list)
    {
        _seen = list;
        list.ScrollChanged += (_, _) => Soon();
    }

    /// <summary>The list changed, or there is time again.</summary>
    public void Soon()
    {
        if (!_closing.IsCancellationRequested && !_soon.IsEnabled)
            _soon.Start();
    }

    private void Next()
    {
        if (_seen is not { IsLoaded: true } seen || _isBusy() || _closing.IsCancellationRequested)
            return;
        foreach (var (item, row) in _rows())
        {
            if (_working >= AtOnce)
                return;
            if (item.Small is not null || _tried.Contains(item) || !CanTry(item.Source) || !row.IsLoaded)
                continue;
            double top = row.TranslatePoint(new System.Windows.Point(), seen).Y;
            if (top > seen.ActualHeight)
                return; // the others are below it
            if (top + row.ActualHeight < 0)
                continue;
            _tried.Add(item);
            _ = MakeAsync(item);
        }
    }

    // A video needs FFmpeg. It isn't downloaded for this.
    private static bool CanTry(Source source) => source.Format.Kind == Kind.Video ? Ffmpeg.IsReady : source.Size < LargestFile && Has(source);

    private async Task MakeAsync(FileItem item)
    {
        _working++;
        try
        {
            item.Small = EditWindow.Open(await Preview.SmallAsync(item.Source, 96, _closing.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException) { } // the conversion says what is wrong with it
        finally
        {
            _working--;
        }

        Next();
    }

    public void Dispose()
    {
        _soon.Stop();
        _closing.Cancel();
    }
}
