using Avalonia.Controls.ApplicationLifetimes;
using OddSnap.Toolkit;

namespace OddSnap;

public partial class App
{
    /// <summary>Follows the system to dark, light or another accent, and takes files that Finder gives it.</summary>
    partial void WatchSystem()
    {
        Desktop.Current.LookChanged += () => Dispatcher.BeginInvoke(Theme.OnSystemThemeChanged);
        if (Avalonia.Application.Current?.TryGetFeature(typeof(IActivatableLifetime)) is not IActivatableLifetime lifetime)
            return;
        lifetime.Activated += (_, e) =>
        {
            if (e is FileActivatedEventArgs { Files: var files })
                Receive([.. files.Select(file => file.Path.LocalPath)]);
            else if (e.Kind == ActivationKind.Reopen)
                Receive([]);
        };
    }
}
