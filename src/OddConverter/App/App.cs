using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using OddConverter.Engine;
using OddConverter.Services;
using OddConverter.UI;
using OddSnap.Services;
using OddSnap.UI;
using Velopack;

namespace OddSnap;

/// <summary>
/// The app. It has OddSnap's name here because it is the class behind OddSnap's App.xaml, which holds the styles,
/// title bars and fonts that every window of the family uses. Everything of OddConverter itself is in OddConverter.*.
/// </summary>
public partial class App : Application
{
    private static bool _isNewHere;

    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack starts the program for a moment while it installs, updates or removes it.
        VelopackApp.Build()
#if WINDOWS
            .OnBeforeUninstallFastCallback(_ => CleanUp())
            .OnAfterUpdateFastCallback(_ => FileMenu.Refresh())
#endif
            .Run();
        Ffmpeg.Folder = AppPaths.Parts;

        // The same program is the command line where there is only one file: in an AppImage, or an app of macOS.
        if (args is ["convert", ..])
            return RunCommandLine(args[1..]);

        // For scripts, and for trying it out.
        if (args is ["--file-menu", "on" or "off"])
            return FileMenu.TrySet(args[1] == "on") ? 0 : 1;

        string[] files = [.. args.Where(arg => !arg.StartsWith("--", StringComparison.Ordinal)).Select(Path.GetFullPath)];
        if (!SingleInstance.TryBeFirst() && SingleInstance.HandOver(files))
            return 0;

        PrepareSystem();
        var app = new App { _files = files, _arguments = args };
        app.InitializeComponent();
        return app.Run();
    }

#if WINDOWS
    /// <summary>OddConverter is being removed. Settings stay for the next time, what can be downloaded again does not.</summary>
    private static void CleanUp()
    {
        FileMenu.TrySet(false);
        try { Directory.Delete(AppPaths.Parts, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
#endif

    private static int RunCommandLine(string[] args)
    {
        Unfinished.CleanUp(AppPaths.Data);
        using var stopping = new CancellationTokenSource();
        Console.CancelKeyPress += (_, press) =>
        {
            press.Cancel = !stopping.IsCancellationRequested;
            stopping.Cancel();
        };
        return CommandLine.RunAsync(args, Console.Out, Console.Error, !Console.IsOutputRedirected, stopping.Token).GetAwaiter().GetResult();
    }

    static partial void PrepareSystem();
    partial void WatchSystem();

    private string[] _files = [], _arguments = [];

    internal bool OnlyHasResources { get; init; }

    public static string Version { get; } = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public static string NameAndVersion => "OddConverter " + Version;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (OnlyHasResources)
            return;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, problem) =>
        {
            Log.Error("app", problem.Exception);
            problem.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, problem) => { if (problem.ExceptionObject is Exception ex) Log.Error("app.end", ex); };

        _isNewHere = !File.Exists(AppPaths.SettingsFile);
        Preferences.Load();
        UiScale.Set(Preferences.Current.UiScale);
        Theme.Refresh();
        LocalizationService.ApplyCurrentCulture(Preferences.Current.Language);
        ApplyFluentControlTheme();
        Theme.Changed += ApplyFluentControlTheme;
        var window = OpenMain(_files);
        WatchSystem();
        SingleInstance.Listen(files => Dispatcher.BeginInvoke(() => Receive(files)));
        Dispatcher.BeginInvoke(() => _ = AfterStartAsync(), DispatcherPriority.ApplicationIdle);
        if (_arguments.Contains("--quit-when-shown"))
            window.ContentRendered += (_, _) => { Console.WriteLine("Shown."); Shutdown(); };
    }

    private static MainWindow OpenMain(IEnumerable<string> files)
    {
        var window = new MainWindow();
        window.Closed += (_, _) =>
        {
            if (Current.Windows.OfType<MainWindow>().All(other => other == window))
                Current.Shutdown();
        };
        window.Show();
        window.Add(files);
        return window;
    }

    /// <summary>Files from the right-click menu, "Open with", or a second start.</summary>
    internal static void Receive(string[] files)
    {
        var window = Current.Windows.OfType<MainWindow>().FirstOrDefault() ?? OpenMain([]);
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
        window.Add(files, isMore: true);
    }

    /// <summary>Opens the windows again after the language or the size changed.</summary>
    internal static void OpenAgain()
    {
        var old = Current.Windows.OfType<MainWindow>().First();
        old.Rebuild();
        foreach (var settings in Current.Windows.OfType<SettingsWindow>().ToList())
        {
            settings.Close();
            new SettingsWindow { Owner = old }.Show();
        }
    }

    private async Task AfterStartAsync()
    {
        await Task.Run(() => { Unfinished.CleanUp(AppPaths.Data); FileMenu.RefreshIfMoved(); });
        await WhatsNewWindow.ShowIfDueAsync(Version, _isNewHere);
        if (Preferences.Current.CheckForUpdates)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            await Updates.CheckAsync();
            if (_arguments.Contains("--quit-when-updated"))
                Shutdown(Updates.Ready is null ? 1 : 0);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Updates.ApplyOnExit();
        base.OnExit(e);
    }
}
