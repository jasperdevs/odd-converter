# The window and the command, side by side

Whatever the window can do, the command `oddconverter` can do too, with the same engine and the same results. A test fails when something in the window is missing here. [All commands](COMMANDS.md) has every option.

| In the window | In a terminal |
|---|---|
| "Choose files", "Add files", "Add folder", or drop them | `oddconverter <files or folders>` |
| "Move up", "Move down", for files that become one | The order in which they are written |
| "Remove from the list" | Leave the file out, or use `--no-subfolders` |
| "Convert to" | `--to jpg` |
| "What this file becomes" beside one file | A command for this file |
| "Convert" | Every command converts at once |
| "Cancel" | Ctrl+C |
| "Pause" | None. Terminals have their own way, such as Ctrl+Z |
| "Stop only this one" | Leave the file out |
| "Try again" | The same command again |
| "Start over" | Another command |
| "Where to save" | `-o folder` |
| "Quality and size": "Good quality", "Same quality" | Without any option |
| "Quality and size": "Same quality", from JPG to JPG | `--quality same` |
| "Quality and size": "Smaller file", "Best quality" | `--quality small`, `--quality best` |
| "Quality and size": "Even smaller file", for PDFs | `--quality 40` |
| "Quality and size": "Fit into a file size" | `--fit 10MB` |
| "Quality and size": "Small enough for Discord" | `--fit 20MB` |
| "Quality and size": "Plays everywhere" | Without any option |
| "Quality and size": "Keep as it is" | `--as-is` |
| "Quality and size": "Save as preset...", "Save" | `oddconverter presets --add "For the shop" --to webp --size 1200` |
| "Quality and size": one of your own | `--preset "For the shop"` |
| "Your presets": "Delete" | `oddconverter presets --remove "For the shop"` |
| The size beside the files, before they are converted | `--estimate` |
| "Longest side, in pixels", "Picture height" | `--size 1920`, or `--size 50%` |
| "Quality, 1 to 100" | `--quality 80` |
| "One MP4", "One MP3", "One PDF"; or "Files": "Join into one", "One for each" | `--join`, or `--separate-pdfs` for pictures |
| "Preview and edit" | These options: |
| "Turn left", "Turn right", "Mirror" | `--turn left`, `--turn right`, `--mirror` |
| "Crop" | `--crop 16:9`, or `--crop 800x600+100+50` |
| "Start", "End", also by "Start here" and "End here" | `--start 0:05 --end 1:20` |
| "Pages" | `--pages 1-3,7` |
| "Play", "Pause", "Compare", "Zoom", "Previous page", "Next page", "Reset", "Done" | None. They only show something in the window |
| "Frames per second" | `--fps 30` |
| "Video codec" | `--codec h265` |
| "Bitrate" | `--sound-bitrate 192` |
| "Remove the sound" | `--no-sound` |
| "Draw the subtitles in" | `--draw-subtitles` |
| "Volume": "Evened out", "Louder", or "Much louder" | `--even-volume`, `--louder 6`, or `--louder 12` |
| "Remove the location" | `--remove-location`, `--keep-location` |
| "Remove all details" | `--remove-details` |
| "Show in folder" | `--show` |
| "Empty the list" | None. A command has no list |
| "Copy as command" | It is one already |
| "Settings" | `oddconverter settings` |
| "Language" | `oddconverter settings language de` |
| "UI scale" | `oddconverter settings ui-scale 120` |
| "Show in the right-click menu", also in the window of the first start | `oddconverter settings file-menu on` |
| "Use in the terminal" | `oddconverter settings terminal on` |
| "Names" | `oddconverter settings names "{date} {name}"`, or `--name "{date} {name}"` once |
| "Leave out what is there already" | `oddconverter settings skip-existing on`, or `--skip-existing` once |
| "Always remove the location" | `oddconverter settings remove-location on` |
| "Open the folder" | `oddconverter settings open-folder on` |
| "Tell me" | `oddconverter settings message on` |
| "Use the graphics card" | `oddconverter settings graphics-card on`, or `--graphics never` once |
| "Automatically check for updates" | `oddconverter settings check-updates on` |
| "Show what's new after an update", "Don't show again" | `oddconverter settings show-news on`, and `oddconverter news` shows it |
| "Check for updates", "Restart to update" | `oddconverter update` |
| "Report a problem", "Logs", "GitHub", "Discord", "Website", "Privacy", "Licenses", "Donate" | `oddconverter about` |
| "Get started" in the first window, "Find a setting", "Open menu", "Close", "More options" | None. They only move around in the window |

What only the command can do: `--dry-run`, `--yes`, `--json`, `--files-from`, pipes, `--graphics always`, `oddconverter formats`, and `oddconverter completions`. `oddconverter open holiday` opens the window with these files in it.
