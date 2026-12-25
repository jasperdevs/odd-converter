# Research, December 2026

## Why OddSnap works

One job, and one obvious first action. No account, no ads, nothing leaves the computer. A small download that starts at once. Defaults that are right for most people, with the rest one step away. Short, plain sentences. It looks like a part of the system, on each system. It says what it can't do.

For OddConverter this means: drop files, press Convert. The format is already chosen.

## The others

| App | Good at | What people miss |
|---|---|---|
| [File Converter](https://github.com/Tichau/FileConverter) | Right-click in Explorer, very quick to use | Windows only. [Not in the first Windows 11 menu](https://github.com/Tichau/FileConverter/issues/211). Most wanted: [AVIF, HEIC, Opus, JPEG XL](https://github.com/Tichau/FileConverter/issues?q=is%3Aissue+sort%3Areactions-%2B1-desc) |
| [HandBrake](https://github.com/HandBrake/HandBrake) | Quality, queue | Video only, always encodes again, [not simple](https://news.ycombinator.com/item?id=38329969) |
| [VERT](https://github.com/VERT-sh/VERT) | Friendly, open source, private for pictures | In a browser: slow, size limits, and [video goes to a server by default](https://news.ycombinator.com/item?id=43663865). Most wanted: PDF, tables, JSON |
| [Constrict](https://omgubuntu.co.uk/2025/07/constrict-linux-video-compressor-ffmpeg-gui-ubuntu) | Video to a file size | GNOME only, only that |
| Permute | Looks at home on a Mac | Mac only, paid |
| Format Factory | Many formats | Ads, and [bundled extra software in the past](https://en.wikipedia.org/wiki/OpenCandy) |
| FFmpeg Batch | Everything FFmpeg does | You have to know FFmpeg |
| Websites | Nothing to install | Upload, wait, limits. Zamzar: [50 MB and 2 files a day](https://zamzar.com/faq) for free |

Not looked at closely: Shutter Encoder, XnConvert, Adapter, Converseen, fre:ac.

## What every good one must have

Drop files and folders. Many at once. A good default. HEIC, AVIF, WebP, JPEG XL, Opus. The graphics card. Dates and metadata kept. Dark mode. No limits.

## What nearly all get wrong

- They ask before they help: codecs, bitrates and containers come first.
- They encode again when copying would do. It takes minutes instead of a second, and quality is lost.
- HDR video from phones turns grey.
- Dates, rotation, color profiles and transparency get lost without a word.
- "Error" without a reason, or one bad file stops the rest.
- A result that is larger than the original, without saying so.

## What makes someone switch

One app for pictures, video, sound and data on all three systems. "Make it fit" under 10 MB as a normal choice. A reason for every file that failed.

## What this decided

- **In:** pictures, video, sound, subtitles, tables (CSV, TSV, JSON, XLSX), YAML and TOML, Markdown to HTML, pictures to PDF, PDF to pictures or text.
- **Out, because results are bad without an office program or browser:** Word, PowerPoint or web pages to PDF, PDF to Word, e-books.
- **HEIC is read, not written.** The picture library has no encoder for it. AVIF does the same job and opens in browsers.
- **No tray icon and no start with the system.** A converter that is not converting has no reason to run.
- **FFmpeg is downloaded when the first video or sound comes in** (20 to 70 MB, once, with a checksum). Pictures and data work without it.

## Engines and licenses

- FFmpeg 9, the builds in the PyPI package `imageio-ffmpeg` that OddSnap uses too: one file, fixed address, fixed SHA-256. Built with `--enable-gpl --enable-version3`, so GPL v3. x264, x265, libaom, VP9, Opus, MP3 and zscale are in all of them; NVENC, QSV and AMF on Windows, VideoToolbox on a Mac, NVENC and VAAPI on Linux.
- Magick.NET (Apache-2.0), with libheif, libde265, LibRaw, libjxl, libwebp and aom inside. Version 15 no longer has Intel Macs, so those get 14.
- PDFium (BSD/Apache-2.0) for reading PDF files.
- PDFsharp is AGPL now, ImageSharp wants a license key at build time, QuestPDF has a revenue limit: not used.
