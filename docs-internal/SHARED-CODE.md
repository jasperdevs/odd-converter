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
| `SettingsWindow` | `src/OddConverter/UI` | OddSnap's is full of its own settings. Ours has the same frame, menu, sizes and rows |
| `DoneMessage` | `src/OddConverter/UI` | OddSnap's toast is made for screenshots |
| `TitleBar` | `src/OddConverter.Desktop/TitleBar.Desktop.cs` | On a Mac the tools of the main window are in the title bar, on glass. OddSnap has a sidebar there |
| `Windows.UI.ViewManagement.UISettings` | `src/OddConverter/Shared/UISettings.Windows.cs` | OddSnap's `Theme.Windows.cs` asks Windows for the accent color with it. The real one adds 25 MB, so this makes the one call itself |
| The website | `site/` | Started as OddSnap's: same layout, font and parts, other color, movement, demo, texts and pictures |

## Design

It follows `design/` in [OddSuite](https://github.com/jasperdevs/odd-suite). `scripts/logo/logo.py` draws the logo and makes every icon from it, and `design/logo/logo.py check` there passes. The color is `#D9480F`, and our own movement on the website is that things turn over.

Where it is different, or where the rules left something open:

- The first start is `src/OddConverter/UI/StartWindow.cs`, with the sizes of `design/windows.md`. The search in the settings is OddSnap's `SettingsSearchMatcher` with our own list of what can be found: every row of every page.
- The settings have no "Back up and reset". There are eleven of them, all in one file that can be copied.
- About has no Uninstall. Windows has its own place for that, and on Mac and Linux the app is one file.
- The name is longer than most, so it is up to 400 wide on the first screen of the website.
- The frame around the first screen shows only while a file is dragged over the page.
- `scripts/texts/words.py` holds all English texts against `design/words.md`.
- It is built with .NET 9, like OddSnap. Microsoft ended support for .NET 9 in November 2026, so the family should move to .NET 10 together.

## The Rust engine

`core/` is the start from OddSuite at commit 5d32958, without `walk`, the example, and its tests. `border/`, `csharp/`, and `.cargo/` are changed only there, and copied again. `engine/` is ours: it reads CSV, writes all tables, makes PDFs from Word files, and makes PDFs smaller. After changing its libraries, run `python scripts/licenses.py`. What it brought is in [SPEED.md](SPEED.md).

## The command line

`cli/Odd.Commands` is a copy of `cli/Odd.Commands` in OddSuite at commit 5d32958. It is changed only there, and copied again. Our commands are in `src/OddConverter.Engine/Commands`. After changing one, run the tests once with `UPDATE_COMMANDS=1`, which writes `docs/COMMANDS.md`.

Two things are our own. On Mac and Linux the command is a small script instead of a link, because there the app itself is the program and needs `--cli`. And the app asks before it adds a line to the file of a shell.
