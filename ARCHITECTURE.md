# How OddConverter is made

```
OddConverter.sln
├── src/OddConverter.Engine         everything that converts, without any window
├── src/OddConverter.Cli            the command oddconverter for Windows; elsewhere the app is it
├── src/OddConverter                the app: WPF on Windows, and the source of the other two
├── src/OddConverter.Desktop        the app for Linux and macOS: compiles src/OddConverter again
├── src/OddConverter.Toolkit        OddSnap's stand-in for WPF on those two, compiled from the submodule
├── src/OddConverter.Tests          the engine, with real files of every kind
├── src/OddConverter.Windows.Tests  every window on Windows, in memory
├── src/OddConverter.Desktop.Tests  every window as on a Mac and on Linux, in memory
├── core                            the part of the engine in Rust, and its border to C#
├── external/odd-snap               OddSnap, pinned to one commit
├── scripts/package                 packages for six systems, and trying them out
├── scripts/site                    the films and pictures of the website, made with the real app
└── site                            the website
```

## The engine

`Source.Find` turns files and folders into `Source`s. `Sniffer` looks at what is inside a file, not at its name. A `Job` is one source, a target `Format` and `Options`. `Conversion.RunAsync` runs many jobs: pictures side by side, videos one after another. Each job ends as done, failed, skipped or stopped, with a `Message` that a person can read. `Problems` turns exceptions into those.

- **Pictures** (`Images`): Magick.NET, and PDFium for PDFs.
- **Videos and sound** (`Media`): FFmpeg as a separate program. `Probe` reads what is inside. What fits the target is copied, and only the rest is encoded. "Make it fit" works out a bitrate, lowers the resolution when that looks better, and tries again if the result is too large.
- **Tables** (`Tables`): the Rust engine in `core/engine` reads CSV and writes every table, on all cores. ExcelDataReader reads Excel, and C# hands its sheets over.
- **FFmpeg** is not in the download. `Ffmpeg` gets it when it is first needed, checks its SHA-256, and keeps it in the app's data folder.
- **Writing** always goes through `SafeFile`: into a hidden file beside the target, which only gets its name when it is complete. A name that is taken gets a number. Nothing is ever overwritten, and what is left of a crash is cleaned up at the next start.

## The app

`UI/MainWindow` shows `FileGroup`s: files of the same kind, which become the same thing. `Services/Presets` are the choices in plain words. Settings are in `Services/Preferences`, one JSON file. `Updates` uses Velopack with the files of the GitHub releases. `FileMenu` adds the entry to the right-click menu, in the way of each system.

Code for one system is in files like `Name.Windows.cs`, `Name.Mac.cs` or `Name.Linux.cs`.

What comes from OddSnap, and how to move to a newer OddSnap, is in [docs-internal/SHARED-CODE.md](docs-internal/SHARED-CODE.md).

## Tests

```bash
dotnet test
```

The window tests open every window in every state, dark and light. They save pictures of them when `ODDCONVERTER_TEST_PICTURES` is a folder.

## A release

1. Set the version in `Directory.Build.props`, and write what changed in `docs/CHANGELOG.md`.
2. Commit, then push a tag with the same number: `git tag v1.0.1 && git push origin main v1.0.1`.

Actions then runs all tests, makes the packages, installs and updates and removes each one on its own system, and publishes the release. The website follows by itself.
