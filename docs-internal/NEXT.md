# For the next version

Known when work on 1.0.0 stopped (2026-12-25). Nothing here loses a file or sends anything anywhere.

## Known faults

- "Time left" can jump, for example from 13 to 5 minutes right after going on from a pause. It is too high at the start of a mixed batch.
- A pattern for names that is changed during a conversion is not used for files that still wait. The names shown before are kept on purpose.
- "Fit into a file size" says that it can't get that small, but not how small it could get.
- Excel: a cell with a formula and no saved value becomes empty, without a word.
- An animated PNG as WebP can show its last picture for another time than before.
- Damage in a TS file, or one bad spot in an MP3, can go unnoticed.
- JPEG XL files of other programs with rare color profiles can come out in slightly other colors.
- Names with more than about 250 letters give the message of Windows, not one of ours.
- "Keep as it is" with a part cut out can begin earlier than chosen. The row says where, but not how long the part becomes.
- AVIF of large photos is slow.
- Pictures that are sorted and then joined into one PDF give it a name in the order of their names: "Page 1 - Page 3.pdf", also when page 3 comes first.
- After "Remove the sound" the row doesn't say that the sound is gone, as it does for a location. "Volume" can still be chosen then.
- A row that is done doesn't name the new file when only its format is different, so "With location.jpg · Without location" can be a PNG.

## Wishes of the people who tried it

- Settings and "Add files" as buttons during a conversion.
- "300" as a size means MB. Show the unit.
- A PDF that is added could become a PDF first, and not a JPG. How to make several PDFs smaller one by one is not easy to see.
- "Start" and "End" in the editor read a bit like playing.
- Deleting a preset is only in the settings. The search there doesn't find it with "delete".

## Not tried by a fresh person

Twelve people who had not seen the code tried it. The last one was stopped after ten of 21 jobs and found nothing serious in them. So nobody fresh has tried these again since the last changes: joining videos of different sizes, settings during a conversion, stopping and trying again, and the whole folder at once. The changes themselves were tried in the app, or have tests.

## Never tried

- Playback was never heard by anybody. Tests looked only at pictures and times.
- Real XLS and XLSB files, HDR10+ and Dolby Vision from a phone, camera RAW, PSD.
- Encoding on a real graphics card, a full disk, network drives.
- LibreOffice for documents, `--show`, and Cmd+Q on a Mac during a conversion.
- Translations and the names in the systems' menus were not read by native speakers.

## To do before a release

- New films for the website. Those that are there were made from the real app, but a few versions ago (commit 80271a1). `films.yml` makes new ones and needs a Mac on GitHub. Their lengths are in `site/src/data/features.ts`.
- `package.yml` ran on all six systems for 46d729c. Once more if anything changes.
- The tag, once the owner agrees. Then the README has to say where the download is.
