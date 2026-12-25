# Plan

Whoever continues: read this, then `ARCHITECTURE.md`. The brief of the family is in `.claude/BRIEF.md` on the owner's PC (not in git).

## Shape

- `src/OddConverter.Engine`: everything that converts. No windows. `Formats` (what there is), `Sniffer` (what a file really is), `Images`, `Media` (FFmpeg), `Documents`, `Tables`, `Conversion` (runs many files), `SafeFile` (writes beside the target, then moves).
- `src/OddConverter.Cli`: `oddconvert`, a thin shell over the engine.
- `src/OddConverter`: the app, WPF on Windows. `src/OddConverter.Desktop`: the same files for Linux and macOS.
- `site/`: the website, built by Actions to GitHub Pages.

## Steps

- [x] Research
- [x] Skeleton on three systems
- [ ] Engine: pictures, video and sound, documents, tables, make it fit
- [ ] Command line
- [ ] Main window, options, settings, first start, what's new, updates
- [ ] Right-click menus
- [ ] Actions: build, test, start, pictures, packages
- [ ] Logo and name
- [ ] Website and README
- [ ] Languages
- [ ] Review by someone fresh, fixes
- [ ] Release

## Decisions

- Converted files go beside the originals unless a folder is chosen. The original is never changed or deleted.
- A name that is taken gets " (2)". Nothing is overwritten.
- Videos: if the streams already fit the target, they are copied. Only the stream that does not fit is encoded.
