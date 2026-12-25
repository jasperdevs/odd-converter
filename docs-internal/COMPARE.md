# OddConverter against the best converters

Written on 25 December 2026, from the pages and issue lists of HandBrake, File Converter, CloudConvert, Permute, XnConvert, Shutter Encoder and Squoosh. None of them was run. Clicks are counted from their own instructions, once the file is in the app. "Ours" was tried, unless it says otherwise.

## What people do every week

The order is a judgment. Nobody publishes good numbers. It follows what Smallpdf, CloudConvert and Filestar say about their users, how often a job is searched for, and what is asked for most on GitHub.

| Job | Best other app | Ours |
|---|---|---|
| iPhone photos to JPG | File Converter: right-click, 2 clicks | 1 click, or the right-click menu |
| A video small enough to send | HandBrake: a preset for a length and a size, about 4 clicks | 2 choices, for any length, and never larger than the size |
| Word to PDF | Word. CloudConvert: 3 clicks and an upload | 1 click, without Word. Pages can break elsewhere than in Word |
| PDF to Word | CloudConvert, costs credits | **Not possible.** See below |
| Merge PDFs, take out pages | Websites: 3 to 4 clicks and an upload | Drop them, 1 click. Pages like "1-3, 7" for each |
| A smaller PDF | Websites | 1 click. Only its pictures change, the text stays text |
| Smaller pictures, or another size | Squoosh for one, XnConvert for many | A list of ways, pixels or percent, and before and after for any of them |
| Sound out of a video | File Converter: 2 clicks | 2 clicks |
| A video that plays everywhere | HandBrake: 2 clicks, always encodes | 1 click, copied in seconds when that is enough |
| Cut the start and end off | Permute: a strip with two handles | The same, and typed times |
| Excel to CSV and back | CloudConvert | 1 click |
| E-books | Calibre: about 4 clicks | EPUB both ways. No MOBI or AZW3 |

## Features

| Feature | Who has it | Ours |
|---|---|---|
| Another format for one file | HandBrake, Permute | A small list in its row. It stays when the list gets another format |
| Trim, crop, turn, mirror | Permute, Shutter Encoder, HandBrake | "Preview and edit" in the row |
| Mute, even volume, louder | HandBrake, Permute, Shutter Encoder | "Options" |
| Play it while cutting | Shutter Encoder (not checked in the research, from memory) | Play button in the editor, or the space bar. "Start here" and "End here" take the moment that is shown |
| Take the location out of a JPG and leave the picture alone | ExifTool, in a terminal (from memory) | Yes, and that is what it does by itself |
| Join files | Permute, Shutter Encoder | "One MP4", "One MP3" or "One PDF" beside the format, with arrows for their order. As large as the largest of them |
| The computer stays usable | HandBrake | Conversions give way to every other program |
| Expected size | None of the three before converting | For every list and every file. Exact for pictures and documents, "about" for videos |
| Before and after | Squoosh, one picture at a time | For each picture, also pixel by pixel |
| Small pictures in the list | XnConvert | Yes, also of videos and PDFs |
| Own presets | HandBrake, File Converter, Permute | "Save as preset...", also with `--preset` |
| Names by a pattern | HandBrake, File Converter | {name}, {number}, {date}, shown before converting, also when a name is taken. Only for the list it is typed for. Files that have the format already are copied, so that all of them are there |
| Skip what is there | XnConvert | A switch |
| Pause, time left | HandBrake | For all, time left for each file too |
| Files dropped while it works | HandBrake's queue | They are next |
| Subtitles kept, taken out, drawn in | HandBrake, Shutter Encoder | All three |
| One picture of a video | Permute | JPG or PNG as target, at the chosen start |
| Keep dates and details | Asked for in HandBrake with 47 votes | Yes, for videos too, with what iPhones write. One switch removes them |

## Left out, and why

| What | Why |
|---|---|
| PDF to Word | No free engine that is small gets the layout right. LibreOffice opens a PDF as a drawing. A bad result is worse than none |
| MOBI, AZW3 | Only Calibre writes them, which is 235 to 419 MB. Kindles take EPUB |
| PowerPoint and Excel to PDF without LibreOffice | No small free engine keeps their layout. With LibreOffice installed it works |
| Watching a folder | It needs an app that always runs. The command and the system's scheduler do it |
| Changing the speed | It is editing, and it was not among what people ask for |
| Editing titles and artists | Music players and tag editors do it better. Details are kept or removed |
| Choosing sound tracks | All of them are kept, so nothing has to be chosen |
| Sound from another file | It is editing. A video editor shows whether both are in time |
| A WhatsApp size beside Discord | Its limits differ by phone and by what is sent. A size can be typed |
| One folder where everything goes | Beside the original is where people look first. Another folder can be chosen before converting |
| Deleting originals | They are never touched. That is a promise of the app |
| Quality slider for videos | "Smaller", "Good", "Best" and a size cover what people want from it |
| Turning a JPG without making it anew | It would be a note that says "turned", which some websites ignore. At "Best quality" nobody sees the difference |
| Asking which list a late file belongs to | It joins the work if its list is being converted, and else waits for the next "Convert", which the list says |
| Saying each time that nothing is enlarged | The size in pixels that comes out is shown before converting |
| A quality choice in the window that compares | It shows what is chosen in the list. Two places for one choice would disagree |
| Finding a button or a setting that does not exist by its name ("delete", "threads") | The search is for settings, and there are none for these |
| Opening the settings during a conversion | The buttons there are "Pause" and "Cancel". A settings window that is open already works, and changes the next conversion |
| The date and place of a video in a picture taken from it | A picture from the middle of it has another time. The file keeps the name of the video |
| Settings and "Add files" as buttons while converting | Files can be dropped at any time. The place is for the progress and "Cancel" |
| "It can't get that small" says how small it can get | Only trying would tell, and for a long video that takes as long as converting it |
| The new name in each row before converting | The list says the first ones, and what is taken. The row says it afterwards |
| Exact size of long videos before converting | It would take as long as converting. Three short parts are tried, and it says "about" |

## Still worse than the best other app

- **Copying a part of a video** can only begin where a picture is whole by itself, so a few seconds earlier than chosen. The app says from when. Encoding it is exact.
- **PDF to Word** is not possible.
- **Word to PDF**: in an independent test of 1,000 files, the engine in the app came closer to Word than LibreOffice only when changes were shown, and less close as it comes (52 against 59 of 100). Without the fonts of a document, lines break elsewhere.
- **HandBrake** lets people choose far more about a video: tracks, filters, encoder settings.
- **XnConvert** has more than 80 changes for pictures, such as watermarks and borders.
- **Documents** need a download of 30 to 50 MB the first time, and unpacked it is large.

Sources are in the research of that day: smallpdf.com/pdf-statistics, cloudconvert.com, handbrake.fr/docs, github.com/HandBrake/HandBrake (issues 146, 871, 3588), github.com/Tichau/FileConverter (wiki and issues), software.charliemonroe.net/permute, xnview.com, shutterencoder.com, squoosh.app, github.com/jandira-tech/neurotic_docx_bench.
