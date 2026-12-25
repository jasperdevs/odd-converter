# What comes from OddSnap

OddSnap is a shallow submodule in `external/odd-snap`, pinned to a commit of its `main`. The files below are compiled from there. Moving the pin brings improvements to the look: `git -C external/odd-snap fetch --depth 1 origin main && git -C external/odd-snap checkout FETCH_HEAD`, build all, look at the pictures, commit.

- The whole toolkit (`OddConverter.Toolkit.csproj`) and the XAML generator.
- `src/Shared.props`: what both versions of the app use.
- `OddConverter.csproj` and `OddConverter.Desktop.csproj`, under "From OddSnap": what one system uses.

## Our own version of something shared

| What | Where | Why |
|---|---|---|
| `AppSettings`, `ToastPosition`, `OddSnapUiCaptureVisibility`, `AppDiagnostics` | `src/OddConverter/Shared/Shims.cs` | Shared files name them. OddSnap's own are about screenshots |
| `UninstallService`, `AppStoragePaths`, `Programs`, `WindowsDockRenderer`, `CaptureToolbarWindow` | `src/OddConverter.Desktop/Shims.Desktop.cs` | The same, for Linux and macOS |
| `App` | `src/OddConverter/App/App.cs` | It is the class behind OddSnap's `App.xaml`, so it is called `OddSnap.App` |
| `WhatsNewWindow` | `src/OddConverter/UI` | OddSnap's has its own addresses in it |
| `Windows.UI.ViewManagement.UISettings` | `src/OddConverter/Shared/UISettings.Windows.cs` | OddSnap's `Theme.Windows.cs` asks Windows for the accent color with it. The real one adds 25 MB, so this makes the one call itself |
| The website | `site/` | Started as OddSnap's: same layout, font, colors and parts, other demo, texts and pictures |

## Design

The logo passes OddSuite's `design/logo/logo.py check`. On the website the frame around the hero is a place to drop files, dashed and without OddSnap's corner dots, because those stand for a screenshot.
