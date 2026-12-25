# The window and the command, side by side

Whatever the window can do, the command `oddconverter` can do too, with the same engine and the same results. A test fails when something in the window is missing here. [All commands](COMMANDS.md) has every option.

| In the window | In a terminal |
|---|---|
| "Choose files", "Add files", "Add folder", or drop them | `oddconverter <files or folders>` |
| "Remove from the list" | Leave the file out, or use `--no-subfolders` |
| "Convert to" | `--to jpg` |
| "Convert" | Every command converts at once |
| "Cancel" | Ctrl+C |
| "Try again" | The same command again |
| "Start over" | Another command |
| "Where to save" | `-o folder` |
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
| "Use in the terminal" | `oddconverter settings terminal on` |
| "Always remove the location" | `oddconverter settings remove-location on` |
| "Open the folder" | `oddconverter settings open-folder on` |
| "Tell me" | `oddconverter settings message on` |
| "Use the graphics card" | `oddconverter settings graphics-card on`, or `--graphics never` once |
| "Automatically check for updates" | `oddconverter settings check-updates on` |
| "Show what's new after an update", "Don't show again" | `oddconverter settings show-news on`, and `oddconverter news` shows it |
| "Check for updates", "Restart to update" | `oddconverter update` |
| "Report a problem", "Logs", "GitHub", "Discord", "Website", "Privacy", "Licenses", "Donate" | `oddconverter about` |
| "Open menu", "Close", "More options" | None. They only move around in the window |

What only the command can do: `--dry-run`, `--yes`, `--json`, `--files-from`, pipes, `--graphics always`, `oddconverter formats`, and `oddconverter completions`. `oddconverter open holiday` opens the window with these files in it.
