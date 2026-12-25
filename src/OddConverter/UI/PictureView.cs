using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OddConverter.Engine;
using OddSnap.Helpers;
using OddSnap.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace OddConverter.UI;

/// <summary>
/// A picture as large as there is room for. A frame on it says what is kept, or a line on it has the original on its left
/// and the result on its right.
/// </summary>
internal sealed class PictureView : FrameworkElement
{
    private const double Reach = 14, Smallest = 0.03;
    private static readonly Brush Dark = Frozen(Color.FromArgb(150, 0, 0, 0)), Label = Frozen(Color.FromArgb(190, 0, 0, 0));

    private BitmapSource? _picture, _result;
    private Rect _kept = new(0, 0, 1, 1);
    private bool _cuts;
    private double? _shape;
    private double _line = 0.5, _zoom = 1;
    private Point _middle = new(0.5, 0.5);
    private Grab _grab;
    private Point _from;
    private Rect _before;

    [Flags] private enum Grab { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, All = 16, Line = 32, Picture = 64 }

    public PictureView()
    {
        LocalizationService.SetIsLeftToRight(this, true);
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>Someone moved the frame.</summary>
    public event Action? Cut;

    /// <summary>What is changed, turned already.</summary>
    public BitmapSource? Picture
    {
        get => _picture;
        set { _picture = value; InvalidateVisual(); }
    }

    /// <summary>What it becomes. With it, the two are compared.</summary>
    public BitmapSource? Result
    {
        get => _result;
        set { _result = value; InvalidateVisual(); }
    }

    /// <summary>Whether the result is on its way. The frame stays where it is meanwhile.</summary>
    public bool IsWaiting { get; set; }

    /// <summary>What the two sides say while they are compared.</summary>
    public (string Before, string After) Names { get; set; }

    /// <summary>What is kept, from 0 to 1. Null is all.</summary>
    public Rect? Kept
    {
        get => _cuts ? _kept : null;
        set
        {
            (_cuts, _kept) = (value is not null, value ?? new Rect(0, 0, 1, 1));
            InvalidateVisual();
        }
    }

    /// <summary>How wide the frame is for its height, in pixels of the picture. Null is as someone likes.</summary>
    public double? Shape
    {
        get => _shape;
        set
        {
            _shape = value;
            if (value is not { } shape || _picture is null)
                return;
            var (x, y, width, height) = new Crop { Shape = shape }.Of(_picture.PixelWidth, _picture.PixelHeight);
            Kept = new Rect((double)x / _picture.PixelWidth, (double)y / _picture.PixelHeight, (double)width / _picture.PixelWidth, (double)height / _picture.PixelHeight);
        }
    }

    /// <summary>The frame stays where it is, and keeps this shape from now on.</summary>
    public void KeepShape(double? shape) => _shape = shape;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private Rect Area(BitmapSource picture)
    {
        double scale = Math.Min(ActualWidth / picture.PixelWidth, ActualHeight / picture.PixelHeight);
        double width = picture.PixelWidth * scale * _zoom, height = picture.PixelHeight * scale * _zoom;
        return new Rect(Place(ActualWidth, width, _middle.X), Place(ActualHeight, height, _middle.Y), width, height);

        // In the middle, or so that there is no room beside it.
        static double Place(double room, double size, double middle) => size <= room ? (room - size) / 2 : Math.Clamp(room / 2 - size * middle, room - size, 0);
    }

    /// <summary>What can be seen of it.</summary>
    private Rect Seen(Rect area)
    {
        double left = Math.Max(0, area.X), top = Math.Max(0, area.Y);
        return new Rect(left, top, Math.Max(0, Math.Min(ActualWidth, area.Right) - left), Math.Max(0, Math.Min(ActualHeight, area.Bottom) - top));
    }

    public bool IsZoomed => _zoom > 1;

    /// <summary>Shows every pixel of the pictures that are compared, or all of them.</summary>
    public void Zoom(bool on)
    {
        _middle = new Point(0.5, 0.5);
        SetZoom(on ? Closest : 1);
    }

    /// <summary>One pixel of the picture is one of the screen, but it always becomes clearly larger.</summary>
    private double Closest => _result is null || ActualWidth < 1 || ActualHeight < 1 ? 1
        : Math.Max(2, Math.Max(_result.PixelWidth / ActualWidth, _result.PixelHeight / ActualHeight) / VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 1, Math.Max(1, Closest * 4));
        InvalidateVisual();
        Zoomed?.Invoke();
    }

    /// <summary>It was made larger or smaller.</summary>
    public event Action? Zoomed;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_result is null || Area(_result) is not { Width: > 0, Height: > 0 } area)
            return;
        e.Handled = true;
        var at = e.GetPosition(this);
        // What is under the mouse stays there.
        double x = Math.Clamp((at.X - area.X) / area.Width, 0, 1), y = Math.Clamp((at.Y - area.Y) / area.Height, 0, 1), before = _zoom;
        SetZoom(_zoom * Math.Pow(1.25, e.Delta / 120.0));
        double grown = _zoom / before;
        _middle = new Point(x + (ActualWidth / 2 - at.X) / (area.Width * grown), y + (ActualHeight / 2 - at.Y) / (area.Height * grown));
        InvalidateVisual();
    }

    private static Rect Part(Rect area, Rect share) => new(area.X + share.X * area.Width, area.Y + share.Y * area.Height, share.Width * area.Width, share.Height * area.Height);

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (_picture is null || ActualWidth < 1 || ActualHeight < 1)
            return;
        if (_result is not null)
        {
            Compare(drawing, _result);
            return;
        }

        var area = Area(_picture);
        drawing.DrawImage(_picture, area);
        if (!_cuts)
            return;
        var kept = Part(area, _kept);
        drawing.DrawRectangle(Dark, null, new Rect(area.X, area.Y, area.Width, Math.Max(0, kept.Y - area.Y)));
        drawing.DrawRectangle(Dark, null, new Rect(area.X, kept.Bottom, area.Width, Math.Max(0, area.Bottom - kept.Bottom)));
        drawing.DrawRectangle(Dark, null, new Rect(area.X, kept.Y, Math.Max(0, kept.X - area.X), kept.Height));
        drawing.DrawRectangle(Dark, null, new Rect(kept.Right, kept.Y, Math.Max(0, area.Right - kept.Right), kept.Height));
        drawing.DrawRectangle(null, new Pen(Brushes.White, 1.5), kept);
        var corner = new Pen(Brushes.White, 4);
        const double Long = 16;
        foreach (var (x, y, right, down) in new[] { (kept.X, kept.Y, 1, 1), (kept.Right, kept.Y, -1, 1), (kept.X, kept.Bottom, 1, -1), (kept.Right, kept.Bottom, -1, -1) })
        {
            drawing.DrawLine(corner, new Point(x - right * 2, y), new Point(x + right * Math.Min(Long, kept.Width / 2), y));
            drawing.DrawLine(corner, new Point(x, y - down * 2), new Point(x, y + down * Math.Min(Long, kept.Height / 2)));
        }
    }

    private void Compare(DrawingContext drawing, BitmapSource result)
    {
        // The original as far as it is kept, in the place of the result.
        var area = Area(result);
        var seen = Seen(area);
        double line = Math.Round(seen.X + seen.Width * _line);
        drawing.PushClip(new RectangleGeometry(new Rect(area.X, area.Y, Math.Max(0, line - area.X), area.Height)));
        var whole = new Rect(area.X - _kept.X / _kept.Width * area.Width, area.Y - _kept.Y / _kept.Height * area.Height, area.Width / _kept.Width, area.Height / _kept.Height);
        drawing.DrawImage(_picture!, whole);
        drawing.Pop();
        drawing.PushClip(new RectangleGeometry(new Rect(line, area.Y, Math.Max(0, area.Right - line), area.Height)));
        drawing.DrawImage(result, area);
        drawing.Pop();
        drawing.DrawRectangle(Brushes.White, null, new Rect(line - 1, seen.Y, 2, seen.Height));
        var middle = new Point(line, seen.Y + seen.Height / 2);
        drawing.DrawEllipse(Brushes.White, new Pen(Label, 1), middle, 13, 13);
        var arrow = new Pen(Brushes.Black, 1.5);
        foreach (int side in new[] { -1, 1 })
        {
            drawing.DrawLine(arrow, new Point(middle.X + side * 8, middle.Y), new Point(middle.X + side * 4, middle.Y - 4));
            drawing.DrawLine(arrow, new Point(middle.X + side * 8, middle.Y), new Point(middle.X + side * 4, middle.Y + 4));
        }

        Say(Names.Before, left: true);
        Say(Names.After, left: false);

        void Say(string words, bool left)
        {
            var text = new FormattedText(words, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight, new Typeface(UiChrome.UiFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var box = new Rect(left ? seen.X + 8 : seen.Right - 8 - text.Width - 16, seen.Y + 8, text.Width + 16, text.Height + 8);
            if (words.Length == 0 || box.Width > seen.Width / 2)
                return;
            drawing.DrawRoundedRectangle(Label, null, box, 4, 4);
            drawing.DrawText(text, new Point(box.X + 8, box.Y + 4));
        }
    }

    private Grab At(Point at)
    {
        if (_picture is null)
            return Grab.None;
        if (_result is not null)
        {
            var seen = Seen(Area(_result));
            return _zoom > 1 && Math.Abs(at.X - (seen.X + seen.Width * _line)) > Reach ? Grab.Picture : Grab.Line;
        }

        if (!_cuts || IsWaiting)
            return Grab.None;
        var kept = Part(Area(_picture), _kept);
        if (!Rect.Inflate(kept, Reach, Reach).Contains(at))
            return Grab.None;
        var grab = Grab.None;
        // Of two sides that are close together, the nearer one.
        if (Math.Min(Math.Abs(at.X - kept.X), Math.Abs(at.X - kept.Right)) <= Reach)
            grab |= Math.Abs(at.X - kept.X) < Math.Abs(at.X - kept.Right) ? Grab.Left : Grab.Right;
        if (Math.Min(Math.Abs(at.Y - kept.Y), Math.Abs(at.Y - kept.Bottom)) <= Reach)
            grab |= Math.Abs(at.Y - kept.Y) < Math.Abs(at.Y - kept.Bottom) ? Grab.Top : Grab.Bottom;
        return grab == Grab.None ? Grab.All : grab;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _from = e.GetPosition(this);
        _before = _kept;
        _grab = At(_from);
        if (_grab == Grab.None)
            return;
        CaptureMouse();
        e.Handled = true;
        if (_grab == Grab.Line)
            MoveLine(_from.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_grab == Grab.None)
        {
            Cursor = At(at) switch
            {
                Grab.None => Cursors.Arrow,
                Grab.All or Grab.Picture => Cursors.SizeAll,
                Grab.Left or Grab.Right or Grab.Line => Cursors.SizeWE,
                Grab.Top or Grab.Bottom => Cursors.SizeNS,
                Grab.Left | Grab.Top or Grab.Right | Grab.Bottom => Cursors.SizeNWSE,
                _ => Cursors.SizeNESW,
            };
            return;
        }

        if (_grab == Grab.Line)
            MoveLine(at.X);
        else if (_grab == Grab.Picture)
            Pull(at);
        else if (_picture is not null && Area(_picture) is { Width: > 0, Height: > 0 } area)
            Move(_grab, (at.X - _from.X) / area.Width, (at.Y - _from.Y) / area.Height);
    }

    /// <summary>Another part of the picture comes into view.</summary>
    private void Pull(Point to)
    {
        if (_result is null || Area(_result) is not { Width: > 0, Height: > 0 } area)
            return;
        // Never further than its edge, or it would seem stuck on the way back.
        double x = Math.Min(0.5, ActualWidth / 2 / area.Width), y = Math.Min(0.5, ActualHeight / 2 / area.Height);
        _middle = new Point(Math.Clamp(Math.Clamp(_middle.X, x, 1 - x) - (to.X - _from.X) / area.Width, x, 1 - x), Math.Clamp(Math.Clamp(_middle.Y, y, 1 - y) - (to.Y - _from.Y) / area.Height, y, 1 - y));
        _from = to;
        InvalidateVisual();
    }

    private void MoveLine(double x)
    {
        if (_result is null)
            return; // it ended while the line was held
        var area = Seen(Area(_result));
        _line = Math.Clamp((x - area.X) / Math.Max(1, area.Width), 0, 1);
        InvalidateVisual();
    }

    /// <param name="across">How far since it was taken hold of, as a share of the picture.</param>
    private void Move(Grab grab, double across, double down)
    {
        double left = _before.X, top = _before.Y, right = _before.Right, bottom = _before.Bottom;
        if (grab == Grab.All)
        {
            _kept = new Rect(Math.Clamp(left + across, 0, 1 - _before.Width), Math.Clamp(top + down, 0, 1 - _before.Height), _before.Width, _before.Height);
        }
        else
        {
            if (grab.HasFlag(Grab.Left)) left = Math.Clamp(left + across, 0, right - Smallest);
            if (grab.HasFlag(Grab.Right)) right = Math.Clamp(right + across, left + Smallest, 1);
            if (grab.HasFlag(Grab.Top)) top = Math.Clamp(top + down, 0, bottom - Smallest);
            if (grab.HasFlag(Grab.Bottom)) bottom = Math.Clamp(bottom + down, top + Smallest, 1);
            if (_shape is { } shape)
            {
                // The side that is not held follows, as far as there is room.
                double share = shape * _picture!.PixelHeight / _picture.PixelWidth;
                bool isUpright = grab is Grab.Top or Grab.Bottom;
                double width = isUpright ? (bottom - top) * share : right - left;
                double most = Math.Min(grab.HasFlag(Grab.Left) ? _before.Right : 1 - _before.X, (grab.HasFlag(Grab.Top) ? _before.Bottom : 1 - _before.Y) * share);
                width = Math.Clamp(width, Math.Min(Smallest, most), most);
                double height = width / share;
                if (grab.HasFlag(Grab.Left)) left = _before.Right - width; else (left, right) = (_before.X, _before.X + width);
                if (grab.HasFlag(Grab.Top)) top = _before.Bottom - height; else (top, bottom) = (_before.Y, _before.Y + height);
                if (grab.HasFlag(Grab.Left)) right = _before.Right;
                if (grab.HasFlag(Grab.Top)) bottom = _before.Bottom;
            }

            _kept = new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        InvalidateVisual();
        Cut?.Invoke();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e) => _grab = Grab.None;

    /// <summary>The arrow keys move the frame or the line, and with Shift they change how large the frame is.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        const double Step = 0.01;
        var (across, down) = e.Key switch { Key.Left => (-Step, 0.0), Key.Right => (Step, 0.0), Key.Up => (0.0, -Step), Key.Down => (0.0, Step), _ => (0.0, 0.0) };
        if ((across, down) == (0, 0) || _result is null && !_cuts)
            return;
        e.Handled = true;
        if (_result is not null)
        {
            _line = Math.Clamp(_line + across * 2, 0, 1);
            InvalidateVisual();
            return;
        }

        _before = _kept;
        Move(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? Grab.All : _shape is not null || across != 0 && down != 0 ? Grab.Right | Grab.Bottom : across != 0 ? Grab.Right : Grab.Bottom, across, down);
    }

    // For tests
    internal void DivideForTest(double across)
    {
        _line = across;
        InvalidateVisual();
    }

    internal void MoveForTest(string side, double across, double down)
    {
        _before = _kept;
        Move(Enum.Parse<Grab>(side), across, down);
    }
}
