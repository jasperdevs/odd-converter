using System.IO;
using System.Security;
using OddConverter.Engine;

namespace OddConverter.Services;

internal static partial class FileMenu
{
    public static partial string Note => OperatingSystem.IsMacOS() ? "In Finder it is at the end of the menu, or under “Services”." : "In Files it is under “Scripts”, in Dolphin and others directly in the menu.";

    private static string Home => Root ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Data => Root is null && Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } own ? own : Path.Combine(Home, ".local", "share");

    private static string Workflow => Path.Combine(Home, "Library", "Services", "Convert with OddConverter.workflow");

    private static string WorkflowSteps => Path.Combine(Workflow, "Contents", "document.wflow");

    // Nautilus has its scripts, KDE its service menus, and the other file managers show programs under "Open with".
    private static string NautilusScript => Path.Combine(Data, "nautilus", "scripts", "Convert with OddConverter");
    private static string KdeMenu => Path.Combine(Data, "kio", "servicemenus", "oddconverter.desktop");
    private static string Picture => Path.Combine(Data, "icons", "hicolor", "256x256", "apps", "oddconverter.png");
    private static string Entry => Path.Combine(Data, "applications", "oddconverter-files.desktop");

    public static partial bool IsOn => OperatingSystem.IsMacOS() ? Directory.Exists(Workflow) : File.Exists(KdeMenu);

    private static partial bool PointsNowhere =>
        IsOn && !File.ReadAllText(OperatingSystem.IsMacOS() ? WorkflowSteps : NautilusScript).Contains(OperatingSystem.IsMacOS() ? SecurityElement.Escape(ForShell(Program))! : ForShell(Program), StringComparison.Ordinal);

    private static partial void Add()
    {
        if (OperatingSystem.IsMacOS())
            AddToFinder();
        else
            AddToLinux();
    }

    private static partial void Remove()
    {
        if (OperatingSystem.IsMacOS())
        {
            if (Directory.Exists(Workflow))
                Directory.Delete(Workflow, recursive: true);
            return;
        }

        foreach (var file in (string[])[NautilusScript, KdeMenu, Entry, Picture])
            File.Delete(file);
    }

    private static readonly string[] MimeTypes =
    [
        "image/jpeg", "image/png", "image/webp", "image/avif", "image/heic", "image/heif", "image/jxl", "image/gif", "image/tiff", "image/bmp", "image/svg+xml", "image/vnd.microsoft.icon", "image/vnd.adobe.photoshop", "image/x-adobe-dng", "image/x-canon-cr2", "image/x-canon-cr3", "image/x-nikon-nef", "image/x-sony-arw", "image/x-fuji-raf",
        "video/mp4", "video/quicktime", "video/x-matroska", "video/webm", "video/x-msvideo", "video/x-ms-wmv", "video/mpeg", "video/x-flv", "video/3gpp", "video/mp2t",
        "audio/mpeg", "audio/mp4", "audio/x-wav", "audio/flac", "audio/ogg", "audio/x-opus+ogg", "audio/x-aiff", "audio/aac", "audio/x-ms-wma",
        "application/pdf", "text/csv", "text/markdown", "application/json", "application/yaml", "application/toml", "application/x-subrip", "text/vtt", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.ms-excel",
    ];

    private static void AddToLinux()
    {
        string text = OddSnap.Services.LocalizationService.Translate(Text), types = string.Join(';', MimeTypes) + ";inode/directory;";
        Write(NautilusScript, $"#!/bin/sh\nexec {ForShell(Program)} \"$@\"\n", runs: true);
        // An AppImage brings its icon along, but nobody puts it where the menus look for it.
        using (var picture = typeof(FileMenu).Assembly.GetManifestResourceStream("oddconverter.png")!)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Picture)!);
            using var copy = File.Create(Picture);
            picture.CopyTo(copy);
        }

        // Plasma only takes such a menu from a file that may be run.
        Write(KdeMenu, $"[Desktop Entry]\nType=Service\nMimeType={types}\nActions=convert;\nX-KDE-Priority=TopLevel\n\n[Desktop Action convert]\nName={text}\nIcon=oddconverter\nExec={ForDesktop(Program)} %F\n", runs: true);
        Write(Entry, $"[Desktop Entry]\nType=Application\nName=OddConverter\nIcon=oddconverter\nExec={ForDesktop(Program)} %F\nMimeType={types}\nNoDisplay=true\n", runs: false);
    }

    private static void AddToFinder()
    {
        string contents = Path.Combine(Workflow, "Contents");
        Write(Path.Combine(contents, "Info.plist"), $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict>
            <key>NSServices</key><array><dict>
            <key>NSMenuItem</key><dict><key>default</key><string>{SecurityElement.Escape(OddSnap.Services.LocalizationService.Translate(Text))}</string></dict>
            <key>NSMessage</key><string>runWorkflowAsService</string>
            <key>NSRequiredContext</key><dict><key>NSApplicationIdentifier</key><string>com.apple.finder</string></dict>
            <key>NSSendFileTypes</key><array><string>public.item</string></array>
            </dict></array>
            </dict></plist>
            """, runs: false);
        // One step: a shell script that gets the files as its arguments.
        Write(WorkflowSteps, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict>
            <key>AMApplicationBuild</key><string>523</string>
            <key>AMApplicationVersion</key><string>2.10</string>
            <key>AMDocumentVersion</key><string>2</string>
            <key>actions</key><array><dict><key>action</key><dict>
            <key>AMAccepts</key><dict><key>Container</key><string>List</string><key>Optional</key><true/><key>Types</key><array><string>com.apple.cocoa.string</string></array></dict>
            <key>AMActionVersion</key><string>2.0.3</string>
            <key>AMProvides</key><dict><key>Container</key><string>List</string><key>Types</key><array><string>com.apple.cocoa.string</string></array></dict>
            <key>ActionBundlePath</key><string>/System/Library/Automator/Run Shell Script.action</string>
            <key>ActionName</key><string>Run Shell Script</string>
            <key>ActionParameters</key><dict>
            <key>COMMAND_STRING</key><string>{SecurityElement.Escape(ForShell(Program))} "$@" &gt; /dev/null 2&gt;&amp;1 &amp;</string>
            <key>CheckedForUserDefaultShell</key><true/><key>inputMethod</key><integer>1</integer><key>shell</key><string>/bin/sh</string><key>source</key><string></string>
            </dict>
            <key>BundleIdentifier</key><string>com.apple.RunShellScript</string>
            <key>CFBundleVersion</key><string>2.0.3</string>
            <key>CanShowSelectedItemsWhenRun</key><false/><key>CanShowWhenRun</key><true/>
            <key>Class Name</key><string>RunShellScriptAction</string>
            <key>InputUUID</key><string>3B1D5C0A-62F0-4C6C-9C57-2F6E6C1B7A01</string>
            <key>OutputUUID</key><string>3B1D5C0A-62F0-4C6C-9C57-2F6E6C1B7A02</string>
            <key>UUID</key><string>3B1D5C0A-62F0-4C6C-9C57-2F6E6C1B7A03</string>
            </dict><key>isViewVisible</key><true/></dict></array>
            <key>connectors</key><dict/>
            <key>workflowMetaData</key><dict>
            <key>serviceInputTypeIdentifier</key><string>com.apple.Automator.fileSystemObject</string>
            <key>serviceApplicationBundleID</key><string>com.apple.finder</string>
            <key>serviceOutputTypeIdentifier</key><string>com.apple.Automator.nothing</string>
            <key>serviceProcessesInput</key><integer>0</integer>
            <key>workflowTypeIdentifier</key><string>com.apple.Automator.servicesMenu</string>
            </dict></dict></plist>
            """, runs: false);
    }

    private static void Write(string path, string text, bool runs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (runs && !OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
    }

    private static string ForShell(string path) => "'" + path.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>As the standard for .desktop files wants it.</summary>
    private static string ForDesktop(string path) => "\"" + path.Replace("\\", "\\\\\\\\", StringComparison.Ordinal).Replace("\"", "\\\\\"", StringComparison.Ordinal).Replace("`", "\\\\`", StringComparison.Ordinal).Replace("$", "\\\\$", StringComparison.Ordinal).Replace("%", "%%", StringComparison.Ordinal) + "\"";
}
