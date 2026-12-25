using Microsoft.Win32;

namespace OddSnap;

public partial class App
{
    /// <summary>Follows Windows to dark, light, another accent or a contrast theme.</summary>
    partial void WatchSystem()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                Dispatcher.BeginInvoke(Theme.OnSystemThemeChanged);
        };
    }
}
