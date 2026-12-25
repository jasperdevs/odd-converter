using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Unicode;
using Markdig;

namespace OddConverter.Engine;

/// <summary>Reads text whatever its letters are stored as, and makes web pages of Markdown.</summary>
internal static class Texts
{
    static Texts() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <param name="note">When the letters may be wrong.</param>
    public static string Read(string path, out Message? note) => Decode(Bytes(path), out note);

    /// <summary>The same, without a string in between when the file has the usual letters already.</summary>
    public static ReadOnlyMemory<byte> ReadUtf8(string path, out Message? note)
    {
        note = null;
        var bytes = Bytes(path);
        int mark = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
        return TwoBytes(bytes) is null && Utf8.IsValid(bytes) ? bytes.AsMemory(mark) : Encoding.UTF8.GetBytes(Decode(bytes, out note));
    }

    private static byte[] Bytes(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConversionException(Problems.Explain(ex), ex);
        }
    }

    internal static string Decode(byte[] bytes, out Message? note)
    {
        note = null;
        if (TwoBytes(bytes) is { } two) return two.GetString(bytes).TrimStart('\uFEFF');
        if (bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(bytes.AsSpan(3));
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Files from older Windows programs have the letters of their country, which is most likely the one of this computer.
            note = Problems.LettersGuessed;
            int page = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            return Encoding.GetEncoding(page is >= 874 and <= 1258 ? page : 1252).GetString(bytes);
        }
    }

    /// <summary>Whether each letter takes two bytes. Without the mark that says so, every second byte is often 0, which other text never has.</summary>
    internal static Encoding? TwoBytes(ReadOnlySpan<byte> text)
    {
        if (text.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode;
        if (text.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode;
        text = text[..Math.Min(text.Length, 4096)];
        int first = 0, second = 0;
        for (int i = 0; i + 1 < text.Length; i += 2)
        {
            first += text[i] == 0 ? 1 : 0;
            second += text[i + 1] == 0 ? 1 : 0;
        }

        // Even Chinese has commas, digits and line ends.
        return Math.Max(first, second) < Math.Max(1, text.Length / 40) ? null : second > first * 2 ? Encoding.Unicode : first > second * 2 ? Encoding.BigEndianUnicode : null;
    }

    public static (string[] Files, Message? Note) Convert(Source source, Options options)
    {
        string name = options.NameFor(source);
        var how = new MarkdownPipelineBuilder().UseAdvancedExtensions().UseYamlFrontMatter().Build();
        string body = Markdown.ToHtml(Read(source.Path, out var note), how);
        string page = $$"""
            <!doctype html>
            <html>
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{WebUtility.HtmlEncode(name)}}</title>
            <style>
            :root { color-scheme: light dark }
            body { max-width: 44rem; margin: 3rem auto; padding: 0 1.25rem; font: 1rem/1.6 system-ui, sans-serif }
            h1, h2, h3, h4 { line-height: 1.25; margin: 2em 0 .6em }
            h1 { margin-top: 0 }
            img { max-width: 100% }
            pre, code { font-family: ui-monospace, Consolas, monospace; font-size: .9em }
            pre { padding: 1rem; overflow-x: auto; border-radius: .5rem; background: rgb(128 128 128 / .14) }
            table { border-collapse: collapse }
            th, td { padding: .4rem .75rem; border: 1px solid rgb(128 128 128 / .35); text-align: left }
            blockquote { margin: 1rem 0; padding-left: 1rem; border-left: 3px solid rgb(128 128 128 / .4) }
            </style>
            </head>
            <body>
            {{body}}
            </body>
            </html>

            """;
        return ([Images.Save(new UTF8Encoding(false).GetBytes(page.ReplaceLineEndings("\n")), source, Formats.Html, options)], note);
    }
}
