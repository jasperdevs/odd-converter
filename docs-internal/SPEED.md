# How fast OddConverter is

<!-- speed -->
| 100 HEIC photos to JPG | Time |
|---|---|
| OddConverter 1.0.0 | 41.1 s |
| ImageMagick 7.1.2-25 | 1.6 min |

Measured on December 25, 2026, on a computer of GitHub with AMD EPYC 9V45 (4 threads), 16 GB and AMD EPYC 7763 (4 threads), 16 GB, and Windows. The middle of 5 runs.
<!-- /speed -->

| 100 HEIC photos to JPG | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 41.1 s | 720 MB | 361.5 MB |
| ImageMagick 7.1.2-25 | 1.6 min | 225 MB | 394.9 MB |

| 40 s of 1080p H.265 video to H.264, on the processor | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 24.2 s | 626 MB | 51.5 MB |
| HandBrake 1.12.0 | 30.6 s | 865 MB | 28.0 MB |
| FFmpeg 9.1 | 20.7 s | 593 MB | 31.3 MB |

| MKV to MP4, as the app does it by itself | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 583 ms | 69 MB | 256.9 MB |
| HandBrake 1.12.0 | 44.0 s | 871 MB | 51.8 MB |
| FFmpeg 9.1 | 293 ms | 44 MB | 256.9 MB |

| 100 JPG photos to WebP | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 1.2 min | 973 MB | 315.9 MB |
| ImageMagick 7.1.2-25 | 3.0 min | 280 MB | 315.9 MB |

| 100 PNG pictures to JPG | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 8.9 s | 296 MB | 102.2 MB |
| ImageMagick 7.1.2-25 | 17.2 s | 69 MB | 108.3 MB |

| One 12 MP HEIC photo to JPG | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 1.2 s | 197 MB | 3.6 MB |
| ImageMagick 7.1.2-25 | 1.0 s | 225 MB | 3.9 MB |

| 10 minutes of WAV to MP3 | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 7.1 s | 65 MB | 14.4 MB |
| FFmpeg 9.1 | 7.0 s | 39 MB | 14.4 MB |

| A CSV of 200,000 rows to Excel | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 416 ms | 159 MB | 9.6 MB |
| LibreOffice 26.8.3.1 | 6.0 s | 471 MB | 9.1 MB |

| Start, and say the version | Time | Memory | Result |
|---|---|---|---|
| OddConverter 1.0.0 | 61 ms | 34 MB | 0.0 MB |
| ImageMagick 7.1.2-25 | 16 ms | 0 MB | 0.0 MB |
| FFmpeg 9.1 | 42 ms | 0 MB | 0.0 MB |

## What the numbers say

- **Folders** are where it is ahead: it uses every core for its own files. `magick mogrify` does one after the other. OddConverter's photos are also a little smaller, because it writes them as progressive JPGs, which costs a tenth of a second for each.
- **One photo** takes as long as the picture library in it needs, which is the one of ImageMagick. OddConverter needs a little longer than the bare program, because it also starts .NET, keeps dates, and writes to a hidden file first.
- **Video** is FFmpeg's work, and x264 is the same in all three. What differs is how much quality each asks for by itself. See the size of the results.
- **MKV to MP4** copies what already fits. HandBrake always encodes, so it is not what HandBrake is made for. FFmpeg alone is a little quicker, but has to be told to copy.
- **Sound** is one core of FFmpeg's work, the same for both.

## The window

On a computer of GitHub (Windows, x64), December 25, 2026. The time until the window is there and answers, the middle of 10 starts after the first. The memory is what only the app uses, after 20 seconds without anybody touching it.

| | First start | Next starts | Memory | Processor while idle |
|---|---|---|---|---|
| OddConverter 1.0.0 | 4.6 s | 0.41 s | 35 MB | 0 % |
| HandBrake 1.12.0 | 7.9 s | 0.35 s | 13 MB | 0 % |
| OddSnap (sits in the tray, ready for input) | | 0.6 s | 45 MB | |

## Goals

| Goal | |
|---|---|
| Starts in 0.5 s, and no slower than OddSnap | Yes: 0.41 s |
| 1.5 s the first time | No: 4.6 s. The disk of that computer is slow, and HandBrake needs 7.9 s there. Reading .NET and WPF from it is nearly all of the time |
| 0 % of the processor while idle | Yes |
| No more memory than OddSnap | Yes: 35 MB instead of 45 MB |
| As fast as the best known converters | See the tables |

## What became faster, and how

Measured on an Intel Core Ultra 7 265K with Windows 11, December 24, 2026.

| | Before | After | Why |
|---|---|---|---|
| CSV with 200,000 rows to Excel | 1.69 s | 0.32 s | Rust, `core/engine` |
| The same to JSON | 2.00 s | 0.26 s | Rust |
| The same to TSV | 0.41 s | 0.22 s | Rust |
| JPG with 12 megapixels to PNG | 7.1 s of processor time | 1.2 s | PNG packs photos with less effort. The files are 4 % larger, and the pixels are the same |
| The same to JPEG XL | 2.8 s of processor time | 0.6 s | Less effort. It looks slightly better, and is about 15 % larger |

**The same results as before.** Old and new were compared on 231 made-up tables with marks, line ends, emoji, broken quotation marks, and several encodings, to every format and back from Excel: all the same. One thing changed on purpose: `-0` stays `-0` instead of becoming `0`.

**Not in Rust, and why.** Pictures, PDFs, and video are the work of ImageMagick, PDFium, and FFmpeg. Reading Excel is ExcelDataReader, which takes 2.7 s for 200,000 rows. That would be the next one, but it knows many old and strange files, so a change needs a lot of them to compare.

**WebP and AVIF** could be two to four times as fast with less effort. They stay as they are, because both would look worse at the same size.

## How to repeat it

Start the workflow "Speed" on GitHub. It gets the newest versions of the others, makes the files itself, and measures everything. Then:

```bash
gh run download <run> -D measured
python scripts/speed/table.py measured
```

`scripts/speed/speed.py` says at its top how to run it on your own computer. Compare only numbers of one run with each other. `src/OddConverter.Tests/SpeedTests.cs` notices when something becomes many times slower.
