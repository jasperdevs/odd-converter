using System.Net;
using System.Text;
using Markdig;

namespace OddConverter.Engine;

/// <summary>Reads text whatever its letters are stored as, and makes web pages of Markdown.</summary>
internal static class Texts
{
    static Texts() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Read(string path)
    {
        byte[] bytes;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bytes = new byte[file.Length];
            file.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ConversionException(Problems.Explain(ex), ex);
        }

        return Decode(bytes);
    }

    internal static string Decode(byte[] bytes)
    {
        ReadOnlySpan<byte> all = bytes;
        if (all.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(all[3..]);
        if (all.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(all[2..]);
        if (all.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(all[2..]);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1252).GetString(bytes); // files from older Windows programs
        }
    }

    public static (string[] Files, Message? Note) Convert(Source source, Options options)
    {
        string name = Path.GetFileNameWithoutExtension(source.Path);
        var how = new MarkdownPipelineBuilder().UseAdvancedExtensions().UseYamlFrontMatter().Build();
        string body = Markdown.ToHtml(Read(source.Path), how);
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
        return ([Images.Save(new UTF8Encoding(false).GetBytes(page.ReplaceLineEndings("\n")), Conversion.FolderOf(source, options), name, Formats.Html, options.KeepDates ? source : null)], null);
    }
}
