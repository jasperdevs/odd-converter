using System.Windows;
using OddSnap.Services;
using OddSnap.UI;

namespace OddSnap;

/// <summary>
/// The app. It has OddSnap's name here because it is the class behind OddSnap's App.xaml, which holds the styles,
/// title bars and fonts that every window of the family uses. Everything of OddConverter itself is in OddConverter.*.
/// </summary>
public partial class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        PrepareSystem();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    static partial void PrepareSystem();

    internal bool OnlyHasResources { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (OnlyHasResources)
            return;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        Theme.Refresh();
        LocalizationService.ApplyCurrentCulture("auto");
        ApplyFluentControlTheme();
        Theme.Changed += ApplyFluentControlTheme;
        new OddConverter.UI.MainWindow().Show();
    }
}
