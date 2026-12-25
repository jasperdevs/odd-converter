# All commands

Made from the commands themselves. Don't edit it by hand.

`oddconverter` converts pictures, videos, sound, tables, and more on your own computer.

| Command | |
|---|---|
| [`convert`](#convert) | Converts files, and folders with everything in them. |
| [`formats`](#formats) | Shows all formats, or what these files can become. |
| [`presets`](#presets) | Shows your own presets, adds one, or removes one. |
| [`settings`](#settings) | Shows all settings, shows one, or changes one. |
| [`open`](#open) | Opens the window, with these files in it. |
| [`update`](#update) | Gets the newest version. |
| [`news`](#news) | Shows what is new in this version, or in another one. |
| [`about`](#about) | Shows the version, where to get help, and where the settings are. |
| [`completions`](#completions) | Writes completions for powershell, bash, zsh, or fish. |

Ends with 0 when it is done, 1 when something did not work, 2 when the command is wrong, 3 when nobody said yes, and 130 when it was stopped.

## convert

Converts files, and folders with everything in them.

```
oddconverter convert FILE...
```

| Option | |
|---|---|
| `--to FORMAT` | what it becomes, such as jpg, mp4, or mp3. Without it, the most likely one |
| `-o, --output PATH` | a folder, a file, or - for a pipe. Without it, beside the originals |
| `--fit SIZE` | not larger than this, such as 10MB |
| `--quality LEVEL` | small, good, best, or a number from 1 to 100. With same, a JPG only loses its details |
| `--size PIXELS` | the longest side of pictures, or the height of videos, such as 1080 or 50% |
| `--start TIME` | where a video or sound begins, such as 1:23 |
| `--end TIME` | where it ends, counted from the beginning of the original |
| `--turn right\|left\|half` | turn pictures, videos and PDFs |
| `--mirror` | change left and right around |
| `--crop SHAPE` | a shape such as 16:9 or 1:1, or a part such as 800x600+100+50 |
| `--join` | all videos, sounds or PDFs become one file, in this order |
| `--pages LIST` | only these pages of a PDF, such as "1-3, 7" |
| `--remove-location` | take out where a photo or video was taken |
| `--keep-location` | keep it, even if the settings say to remove it |
| `--remove-details` | take out camera, date, author, and location |
| `--separate-pdfs` | a PDF for each picture, instead of one for all |
| `--as-is` | copy video and sound without changing them, if the format can hold them |
| `--codec h264\|h265\|av1\|vp9` | how a video is stored |
| `--fps NUMBER` | pictures per second, for videos |
| `--no-sound` | leave out the sound of a video |
| `--sound-bitrate NUMBER` | in kbit/s, such as 192 |
| `--draw-subtitles` | make them part of the picture, also from a file with the same name |
| `--even-volume` | as loud as music and films on the internet |
| `--louder NUMBER` | by this many decibels, such as 6. 10 sounds twice as loud |
| `--graphics auto\|never\|always` | whether the graphics card helps with videos |
| `--preset NAME` | one of your own presets |
| `--name PATTERN` | names of the new files, such as {name}-small, {number} or {date} |
| `--skip-existing` | leave out files that have a result with this name already |
| `--from FORMAT` | what comes through the pipe, when that can't be seen, such as csv |
| `--files-from FILE` | take the names from this file, one on each line. - reads a pipe |
| `--no-subfolders` | leave out what is in folders inside a folder |
| `--show` | show the new files in their folder when it is done |
| `--dry-run` | show what would happen, and change nothing |
| `--estimate` | only say how large the results will be |
| `--yes` | don't ask. Replaces files that have the name of a result, but never an original |
| `--quiet` | no progress and no notes, only results and errors |
| `--json` | write the result as JSON, one object on each line |
| `-h, --help` | show how it works |

```
oddconverter photo.heic --to jpg
oddconverter *.heic --to jpg
oddconverter holiday --to webp --size 1920 -o small
oddconverter clip.mov --fit 10MB
oddconverter *.jpg -o album.pdf
oddconverter talk.mp4 --start 1:20 --end 2:05
oddconverter one.pdf two.pdf --join -o both.pdf
oddconverter report.docx --to pdf
oddconverter holiday --preset web
oddconverter - --to jpg < photo.heic > photo.jpg
```

## formats

Shows all formats, or what these files can become.

```
oddconverter formats [FILE...]
```

| Option | |
|---|---|
| `--files-from FILE` | take the names from this file, one on each line. - reads a pipe |
| `--json` | write the result as JSON, one object on each line |
| `-h, --help` | show how it works |

```
oddconverter formats photo.heic
oddconverter formats
```

## presets

Shows your own presets, adds one, or removes one.

```
oddconverter presets
```

| Option | |
|---|---|
| `--add NAME` | keeps what the options below say |
| `--remove NAME` | forgets it |
| `--to FORMAT` | what it makes |
| `--fit SIZE` | not larger than this |
| `--quality LEVEL` | small, good, best, or a number from 1 to 100 |
| `--size PIXELS` | the longest side of pictures, or the height of videos |
| `--json` | write the result as JSON, one object on each line |
| `-h, --help` | show how it works |

```
oddconverter presets
oddconverter presets --add web --to webp --size 1920
```

## settings

Shows all settings, shows one, or changes one.

```
oddconverter settings [NAME] [VALUE]
```

| Option | |
|---|---|
| `--json` | write the result as JSON, one object on each line |
| `-h, --help` | show how it works |

```
oddconverter settings
oddconverter settings remove-location
oddconverter settings remove-location on
oddconverter settings language de
```

## open

Opens the window, with these files in it.

```
oddconverter open [FILE...]
```

| Option | |
|---|---|
| `-h, --help` | show how it works |

```
oddconverter open holiday
oddconverter open
```

## update

Gets the newest version.

```
oddconverter update
```

| Option | |
|---|---|
| `--check` | only say if there is one |
| `-h, --help` | show how it works |

```
oddconverter update
oddconverter update --check
```

## news

Shows what is new in this version, or in another one.

```
oddconverter news [VERSION]
```

| Option | |
|---|---|
| `-h, --help` | show how it works |

```
oddconverter news
```

## about

Shows the version, where to get help, and where the settings are.

```
oddconverter about
```

| Option | |
|---|---|
| `--json` | write the result as JSON, one object on each line |
| `-h, --help` | show how it works |

```
oddconverter about
```

## completions

Writes completions for powershell, bash, zsh, or fish.

```
oddconverter completions SHELL
```

| Option | |
|---|---|
| `-h, --help` | show how it works |

```
oddconverter completions powershell >> $PROFILE
oddconverter completions bash > ~/.local/share/bash-completion/completions/oddconverter
oddconverter completions zsh > ~/.zfunc/_oddconverter
oddconverter completions fish > ~/.config/fish/completions/oddconverter.fish
```

## Good to know

- **Settings.** "Always remove the location" and "Use the graphics card" count here too. The folder that is chosen in the window doesn't: results go beside the originals, unless there is an `--output`.
- **Nothing is overwritten.** When a name is taken, the new file gets a number. With `--output album.pdf` it asks first, and in a script it ends with 3 instead. `--yes` replaces what is there. An original is never replaced, and neither is a folder.
- **`--output`** is a folder. When it ends like a file, such as `album.pdf`, it is that file. A folder with such a name needs a `/` at its end.
- **Files without `--to`** become the most likely format, such as HEIC to JPG. `oddconverter formats photo.heic` shows it first.
- **Wildcards** such as `*.heic` work in every terminal, also in quotes.
- **`-`** reads from a pipe, and writes to one unless there is an `--output`. It sees by itself what most files are. Text like CSV needs `--from csv`.
- **Changes to a picture or video** come in this order: `--turn`, `--mirror`, `--crop`, `--size`. So a crop means what is seen after turning.
- **Names** with `--name` can have `{name}`, `{number}`, and `{date}` in them. The number begins at 1, and gets zeros in front when there are ten files or more. The date is when a photo was taken, or else when the file was last changed.
- **`--estimate`** makes pictures and documents to find out how large they get, and throws them away. Of a long video it makes three short parts, so that size is not exact.
- **`--skip-existing`** leaves out files whose result is there already, so a large folder can go on where it stopped.
- **Word files** become a PDF without Word. If LibreOffice is installed, it does that instead. Old Word files and presentations need it.
- **Pandoc** is downloaded the first time a document needs it: 30 to 50 MB. `ODDCONVERTER_PANDOC` names another one to use.
- **FFmpeg** is downloaded the first time a video or a sound needs it: about 25 MB on a Mac, 40 MB on Windows, and up to 70 MB on Linux. `ODDCONVERTER_FFMPEG` names another one to use.
- It works while the app is open or closed, over SSH, and without a screen.

## Where it is

| | |
|---|---|
| Windows, installed | Ready in every new terminal |
| Windows, portable | `current\command\oddconverter.exe`. Turn on "Use in the terminal" in the settings to have it everywhere |
| Mac, Linux | Opening the app once makes it, in `~/.local/bin`. If your terminal doesn't look in there, the app asks before it adds one line to the file your shell reads. Without that: `OddConverter --cli photo.heic --to jpg` |

It needs no administrator. On Windows it is a folder in your own PATH. `oddconverter settings terminal off` takes all of it out again.

## JSON

`--json` writes one object on each line, as soon as it is there. These fields stay as they are. More may be added.

```json
{"file":"/photos/a.heic","state":"converted","from":"heic","to":"jpg","output":"/photos/a.jpg","bytes":900000}
{"file":"/photos/b.heic","state":"failed","error":"empty","message":"The file is empty."}
```

| Field | |
|---|---|
| `file` | The original, with its full path. `-` when it came through a pipe |
| `state` | `converted`, `unchanged`, `failed`, `planned` with `--dry-run`, or `estimated` with `--estimate` |
| `from`, `to` | Formats, with the names that `oddconverter formats --json` has |
| `output`, `bytes` | The new file and its size. A PDF with many pages becomes many pictures, and each has a line. Many pictures in one PDF have a line each too, with the same `output` |
| `error` | `missing`, `empty`, `damaged`, `unknown-format`, `cannot-become`, `cannot-fit`, `cannot-save`, `disk-full`, `in-use`, `no-access`, or `other` |
| `message` | The reason or a note, in English. It can change |
| `isExact` | With `--estimate`: whether the new file will have exactly this size |
| `isLoss` | Whether the note is about something of the original that is not in the new file |

`formats` writes `id`, `name`, `kind`, `extensions`, `reads`, and `makes`, or for files `file`, `format`, `bytes`, `isAnimated`, and `targets`. `settings` and `about` write `name` and `value`.
