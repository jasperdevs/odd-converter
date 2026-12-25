<p align="center">
  <img src="assets/readme/banner.webp" alt="OddConverter, a free file converter for Windows, Mac, and Linux" width="100%" />
</p>

<p align="center">
  Drop your files and press Convert. Pictures, videos, sound, documents, and tables, all on your own computer.
  <br />
  OddConverter is fast, free, open source, and modern. No uploads, no account, no ads.
</p>

<p align="center">
  <strong>The first version is on its way.</strong> There is no download yet.
</p>

<p align="center">
  <a href="https://jasperdevs.github.io/odd-converter/"><img src="assets/readme/website.svg" alt="Website" height="48" /></a>
</p>

<p align="center">
  <img src="site/public/assets/site/fit.webp" alt="A video of 53 MB is made to fit into 25 MB" width="100%" />
</p>

## Everything it does

<table>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/pictures.webp" alt="" width="100%" /><strong>Pictures</strong><br />HEIC, AVIF, WebP, JPEG XL, SVG, PSD, and camera RAW become a JPG, PNG, or whatever you need.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/video.webp" alt="" width="100%" /><strong>Videos</strong><br />MP4, MOV, MKV, WebM, AVI, WMV, and more.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/sound.webp" alt="" width="100%" /><strong>Sound</strong><br />MP3, M4A, WAV, FLAC, OGG, and Opus, or the sound of a video.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/pdf.webp" alt="" width="100%" /><strong>PDFs</strong><br />Pictures into one PDF, and a PDF into pictures or text. Join them, take pages out, or make them smaller.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/tables.webp" alt="" width="100%" /><strong>Tables and data</strong><br />Excel, CSV, and TSV, and between JSON, YAML, and TOML.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/animations.webp" alt="" width="100%" /><strong>Animations</strong><br />A GIF into a small video or a WebP, and back.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/documents.webp" alt="" width="100%" /><strong>Documents</strong><br />Word, OpenDocument, EPUB, HTML, and Markdown into a PDF, or into each other.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/cut.webp" alt="" width="100%" /><strong>Cut, crop, and turn</strong><br />Play a video, drag its ends, crop it, or join several into one.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/compare.webp" alt="" width="100%" /><strong>See it first</strong><br />Before and after, and how large the new file will be.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/copy.webp" alt="" width="100%" /><strong>Seconds, not minutes</strong><br />Video that already fits is copied and not encoded again.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/folders.webp" alt="" width="100%" /><strong>Whole folders</strong><br />Hundreds of files at once, with their folders.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/reasons.webp" alt="" width="100%" /><strong>It says why</strong><br />If a file can't be converted, you see the reason, and the others go on.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/location.webp" alt="" width="100%" /><strong>Remove the location</strong><br />Before you share a photo or a video.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/menu.webp" alt="" width="100%" /><strong>Right-click a file</strong><br />In Explorer, in Finder, and in the file managers of Linux.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/look.webp" alt="" width="100%" /><strong>Looks at home</strong><br />On Windows, Mac, and Linux, dark or light.</td>
  </tr>
</table>

It never changes, deletes, or overwrites a file you had. Dates, rotation, color profiles, and transparency stay, as long as the new format can hold them.

<details>
<summary><strong>All formats</strong></summary>
<br />

| | Opens | Makes |
| --- | --- | --- |
| Pictures | JPG, PNG, WebP, AVIF, JPEG XL, GIF, TIFF, BMP, ICO, HEIC, SVG, PSD, TGA, JPEG 2000, QOI, DDS, RAW | JPG, PNG, WebP, AVIF, JPEG XL, GIF, TIFF, BMP, ICO |
| Video | MP4, MOV, MKV, WebM, AVI, WMV, FLV, MPEG, TS, 3GP, OGV, MXF | MP4, MOV, MKV, WebM |
| Sound | MP3, M4A, WAV, FLAC, OGG, Opus, AIFF, AAC, WMA, AMR, AC-3, APE, WavPack, CAF, MKA | MP3, M4A, WAV, FLAC, OGG, Opus, AIFF |
| Subtitles | SRT, VTT, ASS | SRT, VTT, ASS |
| Documents | PDF, Word, OpenDocument, RTF, EPUB, HTML, Markdown | PDF, Word, OpenDocument, RTF, EPUB, HTML, Markdown, Text |
| Tables | Excel, Excel 97, CSV, TSV | Excel, CSV, TSV |
| Data | JSON, YAML, TOML | JSON, YAML, TOML |

</details>

A PDF can't become a Word file, because the result would be bad. PowerPoint and Word 97 files become a PDF if you have LibreOffice, which is free. OddConverter downloads Pandoc the first time some documents need it.

## In the terminal too

<p align="center">
  <img src="site/public/assets/site/commands.webp" alt="A folder and a video are converted in a terminal" width="100%" />
</p>

Everything OddConverter does, a script can do as well. `oddconverter` is in every download, and needs no administrator.

Turn a photo of an iPhone into a JPG:

```bash
oddconverter photo.heic --to jpg
```

Make smaller copies of a whole folder:

```bash
oddconverter holiday --to webp --size 1920 -o small
```

Make a video fit into 10 MB:

```bash
oddconverter clip.mov --fit 10MB
```

Put pictures into one PDF:

```bash
oddconverter *.jpg -o album.pdf
```

Cut a part out of a video:

```bash
oddconverter talk.mp4 --start 1:20 --end 2:05
```

Get the answers as JSON, for a script:

```bash
oddconverter holiday --to jpg --json
```

It works with pipes, and never overwrites a file unless you say `--yes`. [All commands](docs/COMMANDS.md), and the same [side by side with the window](docs/FEATURES.md).

## Build from source

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) or newer, and [Rust](https://rustup.rs).

```bash
git clone --recurse-submodules --shallow-submodules https://github.com/jasperdevs/odd-converter.git
cd odd-converter
dotnet run --project src/OddConverter            # Windows
dotnet run --project src/OddConverter.Desktop    # Linux and macOS
```

All three come from the same code. [ARCHITECTURE.md](ARCHITECTURE.md) explains how that works.

## Contributing

Ask in the [Discord](https://discord.gg/SbqR2C2wBC). It is one server for all apps of the family. Pull requests are welcome. For a larger change, open an issue first. Donations help keep OddConverter free.

<p>
  <a href="https://github.com/jasperdevs/odd-converter/issues/new/choose"><img src="assets/readme/report.svg" alt="Report a problem" height="48" /></a>
  &nbsp;
  <a href="https://ko-fi.com/T6T71X9ZAM"><img src="assets/readme/kofi.svg" alt="Donate on Ko-fi" height="48" /></a>
  &nbsp;
  <a href="https://www.paypal.com/paypalme/9KGFX"><img src="assets/readme/paypal.svg" alt="Donate with PayPal" height="48" /></a>
</p>

From the maker of [OddSnap](https://getoddsnap.com/), a free screenshot tool. OddConverter uses its windows, and [FFmpeg, Magick.NET, and other open source parts](THIRD-PARTY-NOTICES.md).

## License

[GPL-3.0](LICENSE)
