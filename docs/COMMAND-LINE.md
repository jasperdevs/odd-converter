# OddConverter in a terminal

Whatever the window can do, the command `oddconverter` can do too, with the same engine and the same results. It works while the app is open or closed, over SSH, and without a screen.

```
oddconverter photo.heic --to jpg
oddconverter *.heic --to jpg
oddconverter holiday --to webp --size 1920 -o small
oddconverter clip.mov --fit 10MB
oddconverter *.jpg -o album.pdf
oddconverter - --to jpg < photo.heic > photo.jpg
```

`oddconverter --help` shows all commands, and `oddconverter settings --help` shows one of them.

## Where it is

| | |
|---|---|
| Windows, installed | Ready in every new terminal |
| Windows, portable | `current\cli\oddconverter.exe`. Turn on "Use OddConverter in a terminal" in the settings to have it everywhere |
| Mac, Linux | Ready in every new terminal once the app was opened for the first time. Without that: `OddConverter --cli photo.heic --to jpg` |

It needs no administrator. On Windows it is a folder in your own PATH. On Mac and Linux it is a small file in `~/.local/bin`, and one line in the file your shell reads, if it doesn't look in there yet. `oddconverter settings terminal off` takes both out again.

## The window and the command, side by side

A test fails when something in the window is missing here.

| In the window | In a terminal |
|---|---|
| "Choose files", "Add files", "Add folder", or drop them | `oddconverter <files or folders>` |
| "Remove from the list" | Leave the file out, or use `--no-subfolders` |
| "Convert to" | `--to jpg` |
| "Convert" | Every command converts at once |
| "Cancel" | Ctrl+C |
| "Try again" | The same command again |
| "Start over" | Another command |
| "Where to save" | `--output folder`, or `-o` |
| "Quality and size": "Good quality", "Same quality" | Without any option |
| "Quality and size": "Smaller file", "Best quality" | `--quality small`, `--quality best` |
| "Quality and size": "Fit into a size" | `--fit 10MB` |
| "Quality and size": "Small enough for Discord" | `--fit 10MB` |
| "Quality and size": "Plays everywhere" | Without any option |
| "Quality and size": "Keep as it is" | `--as-is` |
| "Longest side, in pixels", "Picture height" | `--size 1920` |
| "Quality, 1 to 100" | `--quality 80` |
| "Pages": all in one PDF, or a PDF for each | `-o album.pdf`, or `--separate-pdfs` |
| "Frames per second" | `--fps 30` |
| "Video codec" | `--codec h265` |
| "Bitrate" | `--sound-bitrate 192` |
| "Remove the sound" | `--no-sound` |
| "Remove the location" | `--remove-location`, `--keep-location` |
| "Remove all details" | `--remove-details` |
| "Show in folder" | `--show` |
| "Copy as command" | It is one already |
| "Settings" | `oddconverter settings` |
| "Language" | `oddconverter settings language de` |
| "UI scale" | `oddconverter settings ui-scale 120` |
| "Convert with the right-click menu", "Convert from the right-click menu too", "Turn on", "No thanks" | `oddconverter settings file-menu on` |
| "Use OddConverter in a terminal" | `oddconverter settings terminal on` |
| "Always remove the location" | `oddconverter settings remove-location on` |
| "Open the folder" | `oddconverter settings open-folder on` |
| "Tell me" | `oddconverter settings message on` |
| "Use the graphics card" | `oddconverter settings graphics-card on`, or `--graphics never` once |
| "Automatically check for updates" | `oddconverter settings check-updates on` |
| "Show what's new after an update", "Don't show again" | `oddconverter settings show-news on`, and `oddconverter news` shows it |
| "Check for updates", "Restart to update" | `oddconverter update` |
| "Report a problem", "Logs", "GitHub", "Discord", "Website", "Privacy", "Licenses", "Donate" | `oddconverter about` |
| "Open menu", "Close", "More options" | Only for moving around in the window |

What only the command can do: `--dry-run`, `--yes`, `--json`, pipes, `--graphics always`, `oddconverter formats` and `oddconverter completions`. `oddconverter open holiday` opens the window with these files in it.

## Good to know

- **Settings.** "Always remove the location" and "Use the graphics card" count here too. The folder that is chosen in the window doesn't: results go beside the originals, unless there is an `--output`.
- **Nothing is overwritten.** When a name is taken, the new file gets a number. With `--yes` it replaces the file that is there. An original is never replaced, and neither is a folder.
- **`--output`** is a folder. When it ends like a file, such as `album.pdf`, it is that file. A folder with such a name needs a `/` at its end.
- **Files without `--to`** become the most likely format, such as HEIC to JPG. `oddconverter formats photo.heic` shows it first.
- **Wildcards** such as `*.heic` and `photos/**/*.png` work in every terminal, also in quotes.
- **It never asks.** What it can't decide, it says and ends.
- **FFmpeg** is downloaded the first time a video or a sound needs it, about 30 MB. `ODDCONVERTER_FFMPEG` names another one to use.

## With other programs

- The normal output has the new files, one in each line, and nothing else. In a terminal their sizes are behind them.
- Progress, notes and errors go to the error output. Progress is only shown in a terminal. There are no colors.
- `-` reads from a pipe and writes to one. It sees by itself what most files are. Text like CSV needs `--from csv`.
- Ctrl+C stops it. What is done stays, and nothing half finished is left.

| It ends with | |
|---|---|
| 0 | All went well |
| 1 | Something could not be done, such as a damaged file. The others are converted |
| 2 | It did not understand, and did nothing |
| 130 | It was stopped |

### JSON

`--json` writes one answer at the end. These fields stay as they are. More may be added.

```json
{
  "converted": 1, "unchanged": 0, "failed": 1, "stopped": 0, "planned": 0,
  "files": [
    { "source": "/photos/a.heic", "from": "heic", "to": "jpg", "state": "converted", "files": ["/photos/a.jpg"], "sourceSize": 1200000, "size": 900000 },
    { "source": "/photos/b.heic", "state": "failed", "files": [], "message": "The file is empty.", "problem": "empty" }
  ]
}
```

| Field | |
|---|---|
| `state` | `converted`, `unchanged`, `failed`, `stopped`, or `planned` with `--dry-run` |
| `files` | What was made. A PDF with many pages becomes many pictures |
| `sourceSize`, `size` | In bytes. `size` is that of all new files together |
| `message` | The reason or a note, in English. It can change |
| `isLoss` | Something of the original is not in the new file |
| `problem` | `missing`, `empty`, `damaged`, `unknown-format`, `cannot-become`, `cannot-fit`, `cannot-save`, `disk-full`, `in-use`, `no-access`, or `other` |

`formats`, `settings` and `about` know `--json` too.

## The Tab key

| | |
|---|---|
| PowerShell | `oddconverter completions powershell >> $PROFILE` |
| bash | `oddconverter completions bash > ~/.local/share/bash-completion/completions/oddconverter` |
| zsh | `oddconverter completions zsh > ~/.zfunc/_oddconverter`, with `~/.zfunc` in your `fpath` |
| fish | `oddconverter completions fish > ~/.config/fish/completions/oddconverter.fish` |
