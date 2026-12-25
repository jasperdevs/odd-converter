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
        // The same program is the command line where there is only one file: in an AppImage, or an app of macOS. That comes
        // first, because nothing of a window may start, and an update that waits must not come in between.
        if (args is ["--cli", ..])
        {
            if (args is [_, "update", ..])
                VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
            LoadLanguage();
            return Commands.Run(args[1..], AppCommands.RunAsync);
        }

        // Velopack starts the program for a moment while it installs, updates or removes it.
        VelopackApp.Build()
#if WINDOWS
            .OnAfterInstallFastCallback(_ => TerminalCommand.TrySet(true))
            .OnBeforeUninstallFastCallback(_ => CleanUp())
            .OnAfterUpdateFastCallback(_ =>
            {
                LoadLanguage();
                FileMenu.Refresh();
            })
#endif
            .SetAutoApplyOnStartup(args is not ["--command", ..] && !Unfinished.IsAnyoneBusy(AppPaths.Data)) // it would end what a script converts
            .Run();
        Part.Folder = AppPaths.Parts;

        // command\oddconverter.exe asks for something that only the app can do.
        if (args is ["--command", ..])
        {
            LoadLanguage();
            var (code, text) = AppCommands.RunAsync(args[1..], CancellationToken.None).GetAwaiter().GetResult();
            using var output = Console.OpenStandardOutput();
            output.Write(System.Text.Encoding.UTF8.GetBytes(text));
            return code;
        }

        // Converting takes every core. Someone who wants to cancel should not have to wait for one of them.
        Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;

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
        TerminalCommand.TrySet(false);
        try { Directory.Delete(AppPaths.Parts, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
#endif

    /// <summary>For the text in the right-click menu.</summary>
    private static void LoadLanguage()
    {
        PrepareWithoutScreen();
        Preferences.Load();
        LocalizationService.ApplyCurrentCulture(Preferences.Current.Language);
    }

    static partial void PrepareSystem();
    static partial void PrepareWithoutScreen();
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

        Preferences.Load();
        _isNewHere = Preferences.Current.LastNewsSeen.Length == 0; // the command line may have saved settings before
        UiScale.Set(Preferences.Current.UiScale);
        Theme.Refresh();
        LocalizationService.ApplyCurrentCulture(Preferences.Current.Language);
        ApplyFluentControlTheme();
        Theme.Changed += ApplyFluentControlTheme;
        if (Preferences.Current.Welcomed is null)
            Preferences.Change(to => to.Welcomed = !_isNewHere); // who used it before needs no first start
        WatchSystem();
        SingleInstance.Listen(files => Dispatcher.BeginInvoke(() => Receive(files)));
        Dispatcher.BeginInvoke(() => _ = AfterStartAsync(), DispatcherPriority.ApplicationIdle);
        _ = OpenFirstAsync();
    }

    private async Task OpenFirstAsync()
    {
        // A file that was opened from Finder is told only after the start, and it comes before the first start.
        if (Preferences.Current.Welcomed == false && _files.Length == 0 && OperatingSystem.IsMacOS())
            await Task.Delay(300);
        if (Windows.OfType<MainWindow>().Any())
            return;
        Window window = Preferences.Current.Welcomed == false && _files.Length == 0 ? OpenStart() : OpenMain(_files);
        if (_arguments.Contains("--quit-when-shown"))
            window.ContentRendered += (_, _) => { Console.WriteLine("Shown."); Shutdown(); };
    }

    internal static StartWindow OpenStart()
    {
        var window = new StartWindow();
        window.Closed += (_, _) =>
        {
            if (window.IsPostponed)
                return;
            Preferences.Change(to => to.Welcomed = true);
            // Later, so that nothing opens when the whole app is being closed.
            Current.Dispatcher.BeginInvoke(() => OpenMain([]));
        };
        window.Show();
        return window;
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
        if (Current.Windows.OfType<StartWindow>().FirstOrDefault() is { } start)
        {
            if (files.Length == 0)
            {
                start.Activate();
                return;
            }

            start.Postpone();
        }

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
        await Task.Run(() =>
        {
            Unfinished.CleanUp(AppPaths.Data);
            FileMenu.RefreshIfMoved();
#if !WINDOWS
            // Nothing installs OddConverter here, so the first start does what the installer does on Windows.
            if (_isNewHere && Updates.CanUpdate)
                TerminalCommand.MakeCommand();
            else
                TerminalCommand.RefreshIfMoved();
#endif
        });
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
