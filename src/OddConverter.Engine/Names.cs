using System.Globalization;
using System.Text.RegularExpressions;

namespace OddConverter.Engine;

/// <summary>Names of results by a pattern, such as <c>{name}-small</c> or <c>{date} {number}</c>.</summary>
public static partial class Names
{
    /// <summary>What can be in a pattern. What each means is said beside it in the settings and in docs/COMMANDS.md.</summary>
    public static readonly string[] Parts = ["{name}", "{number}", "{date}"];

    /// <summary>What is wrong with a pattern, or null.</summary>
    public static Message? Check(string pattern)
    {
        if (Part().Matches(pattern).Select(part => part.Value.ToLowerInvariant()).FirstOrDefault(part => !Parts.Contains(part)) is { } unknown)
            return new("There is no {0}. Use {1}.", unknown, string.Join(", ", Parts));
        string rest = Part().Replace(pattern, "");
        if (rest.IndexOfAny(['{', '}']) is >= 0 and var at)
            return new("There is no {0}. Use {1}.", rest[at..], string.Join(", ", Parts));
        if (pattern.Trim().Length > 0 && pattern.Trim(' ', '.').Length == 0)
            return new Message("Names can't have {0} in them.", pattern.Trim());
        return pattern.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ? new Message("Names can't have {0} in them.", "/ \\ : * ? \" < > |") : null;
    }

    /// <summary>How a photo with the name "Beach" would be called.</summary>
    public static string Example(string pattern) => Part().Replace(string.IsNullOrWhiteSpace(pattern) ? "{name}" : pattern.Trim(), part => part.Value.ToLowerInvariant() switch
    {
        "{name}" => "Beach", "{number}" => "1", "{date}" => "2026-07-14", var other => other,
    }) + ".jpg";

    /// <summary>What this file would be called, as the first of so many.</summary>
    /// <param name="number">Which one it is, if others come before it.</param>
    public static string First(string pattern, Source source, int count, int number = 1) => Fill(pattern, source, number, count);

    internal static string Fill(string pattern, Source source, int number, int count)
    {
        string own = Path.GetFileNameWithoutExtension(source.Path);
        // Who types "Party.jpg" doesn't want "Party.jpg.jpg".
        if (Formats.Find(Path.GetExtension(pattern.TrimEnd())) is not null)
            pattern = Path.GetFileNameWithoutExtension(pattern.TrimEnd());
        string name = Part().Replace(pattern, part => part.Value.ToLowerInvariant() switch
        {
            "{name}" => own,
            "{number}" => number.ToString("D" + Math.Max(number, count).ToString(CultureInfo.InvariantCulture).Length, CultureInfo.InvariantCulture),
            "{date}" => DateOf(source).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            var other => other,
        }).Trim();
        return name.Length == 0 ? own : name;
    }

    /// <summary>What two files are called as one, "Contract + Tickets", and what more of them are, "Page 1 - Page 9", or "Logo + 3".</summary>
    internal static string Together(string first, string last, int count) =>
        first == last || first.Length + last.Length > 120 || count > 2 && !Numbers().Replace(first, "").Equals(Numbers().Replace(last, ""), StringComparison.OrdinalIgnoreCase) ? $"{first} + {count - 1}"
        : count == 2 ? $"{first} + {last}" : $"{first} - {last}";

    [GeneratedRegex(@"\d+")] private static partial Regex Numbers();

    /// <summary>When a photo was taken, or else when the file was last changed.</summary>
    private static DateTime DateOf(Source source)
    {
        if (source.Format.Kind == Kind.Picture)
        {
            if (Images.TakenOn(source) is { } taken && DateTime.TryParseExact(taken.Trim('\0', ' '), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date;
        }

        if (source.Format.Kind == Kind.Video && Ffmpeg.IsReady)
        {
            try
            {
                if (MediaInfo.Read(source.Path, default).TakenOn is { } recorded)
                    return recorded;
            }
            catch (Exception ex) when (ex is FfmpegException or ConversionException or IOException)
            {
                // Then the file says it.
            }
        }

        return File.GetLastWriteTime(source.Path);
    }

    [GeneratedRegex(@"\{[^{}]*\}")] private static partial Regex Part();
}
