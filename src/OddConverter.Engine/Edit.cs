using System.Globalization;
using System.Text.RegularExpressions;

namespace OddConverter.Engine;

/// <summary>
/// What someone changed about one file before it is converted: a part of it, turned, or without its edges. First it is
/// turned, then mirrored, then cut, so that a cut means what is seen.
/// </summary>
public sealed record Edit
{
    public static readonly Edit None = new();

    /// <summary>Where a video or sound begins.</summary>
    public TimeSpan Start { get; init; }

    /// <summary>Where it ends, counted from the beginning of the original. Null is its own end.</summary>
    public TimeSpan? End { get; init; }

    /// <summary>To the right, in degrees: 0, 90, 180, or 270.</summary>
    public int Turn { get; init; }

    /// <summary>Left and right are changed around.</summary>
    public bool Mirror { get; init; }

    public Crop? Crop { get; init; }

    internal bool ChangesPicture => Turn != 0 || Mirror || Crop is not null;
    internal bool ChangesLength => Start > TimeSpan.Zero || End is not null;

    /// <summary>How long what is left is.</summary>
    internal TimeSpan LengthOf(TimeSpan whole)
    {
        var end = End is { } wanted && (wanted < whole || whole <= TimeSpan.Zero) ? wanted : whole;
        // Behind the last picture and the last sound there is still a bit of time, but nothing in it.
        return end - Start is var left && left > (Start > TimeSpan.Zero ? TimeSpan.FromMilliseconds(50) : TimeSpan.Zero) ? left : throw new ConversionException(new("It is only {0} long, so nothing is left of it.", Time(whole)));
    }

    /// <summary>How large a picture is once it is turned and cut.</summary>
    internal (int Width, int Height) SizeOf((int Width, int Height) original)
    {
        var turned = Turned(original);
        return Crop?.Of(turned.Width, turned.Height) is { } part ? (part.Width, part.Height) : turned;
    }

    internal (int Width, int Height) Turned((int Width, int Height) original) => Turn % 180 == 0 ? original : (original.Height, original.Width);

    /// <summary>As people write it: 1:23, 0:05.5 or 1:02:03.</summary>
    public static string Time(TimeSpan time)
    {
        string text = time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss\.fff" : @"m\:ss\.fff", CultureInfo.InvariantCulture);
        return text.TrimEnd('0').TrimEnd('.');
    }

    /// <summary>In hundredths of a second, as it is shown.</summary>
    public static TimeSpan Rounded(TimeSpan time) => TimeSpan.FromMilliseconds(Math.Floor((time.TotalMilliseconds + 0.5) / 10) * 10);

    /// <summary>Reads "1:23", "1:02:03.5", "83" and "83s".</summary>
    public static TimeSpan? ParseTime(string text)
    {
        var parts = text.Trim().TrimEnd('s').Replace(',', '.').Split(':');
        double seconds = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            bool isLast = i == parts.Length - 1;
            if (parts.Length > 3 || !double.TryParse(parts[i], isLast ? NumberStyles.AllowDecimalPoint : NumberStyles.None, CultureInfo.InvariantCulture, out double number) || i > 0 && number >= 60)
                return null;
            seconds = seconds * 60 + number;
        }

        return seconds < 1e7 ? TimeSpan.FromSeconds(seconds) : null;
    }
}

/// <summary>What is kept of a picture: as much as fits of a shape like 16:9 from its middle, or a certain part.</summary>
public sealed partial record Crop
{
    /// <summary>How wide it is for its height.</summary>
    public double? Shape { get; init; }

    public double Left { get; init; }
    public double Top { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }

    /// <summary>The numbers go from 0 to 1, instead of being pixels.</summary>
    public bool IsShare { get; init; }

    private string? _written;

    public static Crop Part(double left, double top, double width, double height) => new() { Left = left, Top = top, Width = width, Height = height, IsShare = true };

    internal (int X, int Y, int Width, int Height) Of(int width, int height)
    {
        if (Shape is { } shape)
        {
            double wide = Math.Min(width, height * shape), high = Math.Min(height, width / shape);
            int w = Math.Clamp((int)Math.Round(wide), 1, width), h = Math.Clamp((int)Math.Round(high), 1, height);
            return ((width - w) / 2, (height - h) / 2, w, h);
        }

        double across = IsShare ? width : 1, down = IsShare ? height : 1;
        int x = (int)Math.Round(Left * across), y = (int)Math.Round(Top * down);
        if (x >= width || y >= height)
            throw new ConversionException(new("It is only {0} × {1} pixels large, so nothing is left of it.", width, height));
        return (x, y, Math.Clamp((int)Math.Round(Width * across), 1, width - x), Math.Clamp((int)Math.Round(Height * down), 1, height - y));
    }

    /// <summary>Reads "16:9", "800x600", "800x600+100+50" (from the left and the top) and "50%x50%+25%+0%".</summary>
    public static Crop? Parse(string text)
    {
        text = text.Trim();
        if (Ratio().Match(text) is { Success: true } ratio && Number(ratio, 1) is > 0 and var wide && Number(ratio, 2) is > 0 and var high && wide / high is > 0.01 and < 100)
            return new Crop { Shape = wide / high, _written = text };
        if (Place().Match(text) is not { Success: true } place)
            return null;
        bool isShare = text.Contains('%', StringComparison.Ordinal);
        double by = isShare ? 0.01 : 1;
        var crop = new Crop { Width = Number(place, 1) * by, Height = Number(place, 2) * by, Left = Number(place, 3) * by, Top = Number(place, 4) * by, IsShare = isShare };
        return crop.Width > 0 && crop.Height > 0 && (!isShare || crop is { Width: <= 1, Height: <= 1, Left: < 1, Top: < 1 }) ? crop : null;
    }

    private static double Number(Match match, int group) => match.Groups[group].Success ? double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;

    /// <summary>What <see cref="Parse"/> reads.</summary>
    public override string ToString()
    {
        if (Shape is { } shape)
            return _written ?? FormattableString.Invariant($"{shape:0.####}:1");
        string unit = IsShare ? "%" : "";
        double by = IsShare ? 100 : 1;
        return FormattableString.Invariant($"{Width * by:0.##}{unit}x{Height * by:0.##}{unit}+{Left * by:0.##}{unit}+{Top * by:0.##}{unit}");
    }

    public bool Equals(Crop? other) => other is not null && (Shape, Left, Top, Width, Height, IsShare) == (other.Shape, other.Left, other.Top, other.Width, other.Height, other.IsShare);
    public override int GetHashCode() => HashCode.Combine(Shape, Left, Top, Width, Height, IsShare);

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)[:/](\d+(?:\.\d+)?)$")] private static partial Regex Ratio();
    [GeneratedRegex(@"^(\d+(?:\.\d+)?)%?[x×](\d+(?:\.\d+)?)%?(?:\+(\d+(?:\.\d+)?)%?\+(\d+(?:\.\d+)?)%?)?$", RegexOptions.IgnoreCase)] private static partial Regex Place();
}
