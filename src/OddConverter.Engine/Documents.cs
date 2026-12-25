using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Odd.Core;
using Core = Odd.Core.Engine;

namespace OddConverter.Engine;

/// <summary>
/// Converts Word, OpenDocument, RTF, EPUB, HTML and Markdown. Pandoc does it, a program of its own under GPL v2 or later that
/// OddConverter gets when it is first needed. PDFs of them are made by the Rust engine, or by LibreOffice if someone has it.
/// </summary>
public static class Documents
{
    private const string Host = "https://github.com/jgm/pandoc/releases/download/3.15/pandoc-3.15-";

    public static Part Pandoc { get; } = new("Pandoc", "pandoc-3.15", "pandoc", () => Find(RuntimeInformation.ProcessArchitecture),
        name => name.EndsWith("/bin/pandoc", StringComparison.Ordinal) || name.EndsWith("/pandoc.exe", StringComparison.Ordinal));

    internal static Part.Build Find(Architecture processor) => (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "mac" : "linux", processor) switch
    {
        // Windows on Arm runs it too.
        ("win", _) => new(Host + "windows-x86_64.zip", "e2a4ef90759932b574f4e4afcf624b7f8b9b14cbba8744e86266a9096d351247", 46),
        ("mac", Architecture.Arm64) => new(Host + "arm64-macOS.zip", "71b87dae3a842e217588afcc2a263562eed7e97c262b15793721d7a687f17903", 47),
        ("mac", Architecture.X64) => new(Host + "x86_64-macOS.zip", "90e0c66d00fb4dd2333c11d26498f57093548a68e58a1d0f5ffe874dd8624ca8", 31),
        ("linux", Architecture.Arm64) => new(Host + "linux-arm64.tar.gz", "715e5137b7594c243c4f5462ebae6d62d9d3f5bfa826f4ae833ade5e40a07052", 42),
        ("linux", Architecture.X64) => new(Host + "linux-amd64.tar.gz", "b1b952cf00581713d9141f571b1855bc40fc766061ea97e51bba6f48efa0ddac", 39),
        _ => throw new ConversionException("Pandoc does not come for this processor."),
    };

    /// <summary>Another one to use, for tests and for people who have their own.</summary>
    public static string? Override { get; set; } = Environment.GetEnvironmentVariable("ODDCONVERTER_PANDOC") is { Length: > 0 } path ? path : null;

    public static bool IsReady => Override is not null || Pandoc.IsThere;

    private static string Program => Override ?? (Pandoc.IsThere ? Pandoc.OwnPath : Part.FromSystem("pandoc") ?? throw new ConversionException("This needs Pandoc."));

    private static readonly Lazy<string?> Office = new(FindOffice);

    /// <summary>Whether someone has LibreOffice, which makes PDFs of more than OddConverter can.</summary>
    public static bool HasOffice => Office.Value is not null;

    internal static bool NeedsOffice(Format format) => format == Formats.Doc || format == Formats.Pptx || format == Formats.Ppt || format == Formats.Odp || format.Kind == Kind.Table;

    internal static bool NeedsPandoc(Format from, Format to) =>
        from.Kind == Kind.Document && from != Formats.Pdf && !NeedsOffice(from)
        && !(from == Formats.Markdown && to == Formats.Html)
        && !(to == Formats.Pdf && (from == Formats.Docx || HasOffice && from != Formats.Markdown && from != Formats.Epub && from != Formats.Html));

    public static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        if (source.Format == Formats.Markdown && target == Formats.Html)
            return Texts.Convert(source, options);
        using var work = new TemporaryFolder();
        // Nothing in a name can then be taken for something else, and Pandoc does not find what lies beside it by accident.
        string to = Path.Combine(work.Path, "result" + target.Extension);
        Message? note = null;
        if (target != Formats.Pdf)
        {
            RunPandoc(source, target, to, options, stop);
            string media = Path.Combine(work.Path, "media");
            if (target == Formats.Markdown && Directory.Exists(media))
                return KeepFolder(source, options, to, media, stop);
        }
        else if (HasOffice && source.Format != Formats.Markdown && source.Format != Formats.Epub && source.Format != Formats.Html)
        {
            RunOffice(source, to, work.Path, stop);
        }
        else if (NeedsOffice(source.Format))
        {
            throw new ConversionException("This needs LibreOffice, which is free.");
        }
        else
        {
            string word = source.Path;
            if (source.Format != Formats.Docx)
                RunPandoc(source, Formats.Docx, word = Path.Combine(work.Path, "between.docx"), options, stop);
            progress(0.5);
            note = ToPdf(word, to, stop);
        }

        progress(0.95);
        using var file = new SafeFile(Conversion.FolderOf(source, options), target.Extension);
        Images.CheckSize(new FileInfo(to).Length, options);
        File.Copy(to, file.Path, overwrite: true);
        return ([file.Keep(source, options, target.Extension, stop)], note);
    }

    /// <summary>Markdown can't hold pictures, so they lie beside it.</summary>
    private static (string[], Message?) KeepFolder(Source source, Options options, string text, string media, CancellationToken stop)
    {
        using var all = new SafeFile(Conversion.FolderOf(source, options), "");
        string name = options.NameFor(source) + Formats.Markdown.Extension;
        File.Copy(text, Path.Combine(all.Path, name));
        foreach (string from in Directory.GetFiles(media, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(all.Path, "media", Path.GetRelativePath(media, from));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to);
        }

        return ([Path.Combine(all.Keep(source, options, "", stop), name)], "With its pictures, in a folder.");
    }

    /// <summary>Lays a Word file out and draws it. The function is <c>word</c> in core/engine/src/lib.rs.</summary>
    private static Message? ToPdf(string word, string to, CancellationToken stop)
    {
        try
        {
            var (pdf, missing) = Core.RunAsync("word", new Ask().Bytes(Images.ReadFile(word)), (ref Answer answer) => (answer.Bytes().ToArray(), answer.List((ref Answer font) => font.Text())), cancel: stop).GetAwaiter().GetResult();
            File.WriteAllBytes(to, pdf);
            return missing.Length == 0 ? null : new("Another font stands in for {0}, which this computer does not have.", string.Join(", ", missing.Take(3)));
        }
        catch (EngineException ex) when (ex.Trouble is Trouble.Damaged or Trouble.Crashed)
        {
            throw new ConversionException(Problems.Damaged, ex);
        }
    }

    private static void RunPandoc(Source source, Format target, string to, Options options, CancellationToken stop)
    {
        string folder = Path.GetDirectoryName(to)!, about = Path.Combine(folder, "about.json");
        // Only for documents that say nothing about it themselves.
        File.WriteAllText(about, new System.Text.Json.Nodes.JsonObject { [target == Formats.Epub ? "title" : "pagetitle"] = options.NameFor(source) }.ToJsonString());
        string path = source.Path;
        if (source.Format == Formats.Markdown || source.Format == Formats.Html)
        {
            // Pandoc reads UTF-8 only.
            path = Path.Combine(folder, "source" + source.Format.Extension);
            File.WriteAllBytes(path, Texts.ReadUtf8(source.Path, out _).ToArray());
        }

        var (from, into) = (NameOf(source.Format, reads: true), NameOf(target, reads: false));
        var arguments = new List<string>
        {
            "+RTS", "-M3G", "-RTS", "--from=" + from, "--to=" + into, "--standalone", "--wrap=none", "--eol=lf", "--metadata-file=" + about,
            "--resource-path=" + Path.GetDirectoryName(source.Path), "--output=" + to,
        };
        if (target == Formats.Html)
            arguments.AddRange(["--embed-resources", "--mathml"]);
        if (target == Formats.Markdown)
            arguments.Add("--extract-media=.");
        if (target == Formats.Markdown || target == Formats.Text)
            arguments.Remove("--standalone");
        arguments.Add(path);
        var (code, errors) = Programs.Run(Program, arguments, folder, TimeSpan.FromMinutes(10), stop, info =>
        {
            // A document must not be able to tell anyone that it was opened: nothing is loaded from the internet.
            foreach (string name in new[] { "http_proxy", "https_proxy", "HTTP_PROXY", "HTTPS_PROXY" })
                info.Environment[name] = "http://127.0.0.1:9";
            info.Environment.Remove("no_proxy");
            info.Environment.Remove("NO_PROXY");
        });
        if (code == 251)
            throw new ConversionException("The document is too large.");
        if (code != 0 || !File.Exists(to))
            throw new ConversionException(Problems.Damaged, new InvalidDataException(errors));
    }

    private static string NameOf(Format format, bool reads) => format.Id switch
    {
        "md" => reads ? "markdown+lists_without_preceding_blankline+autolink_bare_uris-raw_tex" : "gfm",
        "txt" => "plain",
        "epub" => reads ? "epub" : "epub3",
        var id => id,
    };

    private static void RunOffice(Source source, string to, string folder, CancellationToken stop)
    {
        // With settings of its own, it also works while LibreOffice is open.
        string settings = Directory.CreateDirectory(Path.Combine(folder, "office")).FullName;
        string copy = Path.Combine(folder, "result" + source.Format.Extension);
        File.Copy(source.Path, copy);
        var (code, errors) = Programs.Run(Office.Value!, ["-env:UserInstallation=" + new Uri(settings).AbsoluteUri, "--headless", "--norestore", "--nolockcheck", "--convert-to", "pdf", "--outdir", folder, copy], folder, TimeSpan.FromMinutes(5), stop);
        if (code != 0 || !File.Exists(to))
            throw new ConversionException(Problems.Damaged, new InvalidDataException(errors));
    }

    private static string? FindOffice()
    {
        string[] places = OperatingSystem.IsWindows()
            ? [.. new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(folder => Path.Combine(Environment.GetFolderPath(folder), "LibreOffice", "program", "soffice.com"))]
            : OperatingSystem.IsMacOS() ? ["/Applications/LibreOffice.app/Contents/MacOS/soffice"] : ["/usr/bin/soffice", "/usr/bin/libreoffice", "/snap/bin/libreoffice"];
        return Array.Find(places, File.Exists) ?? (OperatingSystem.IsWindows() ? null : Part.FromSystem("soffice"));
    }
}

/// <summary>Runs another program without a window, and ends it when it has to.</summary>
internal static class Programs
{
    public static (int Code, string Errors) Run(string program, IEnumerable<string> arguments, string folder, TimeSpan patience, CancellationToken stop, Action<ProcessStartInfo>? prepare = null)
    {
        stop.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = folder,
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        prepare?.Invoke(info);
        using var process = Process.Start(info) ?? throw new ConversionException(Problems.Missing);
        Ffmpeg.EndWithUs.Add(process);
        var pause = Pause.Current;
        pause?.Add(process);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(patience);
            using var killing = limit.Token.Register(() =>
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            });
            process.OutputDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            stop.ThrowIfCancellationRequested();
            return (limit.IsCancellationRequested ? -1 : process.ExitCode, errors);
        }
        finally
        {
            pause?.Remove(process);
        }
    }
}
