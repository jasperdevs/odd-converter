<p align="center">
  <img src="assets/readme/banner.webp" alt="OddConverter, a free file converter for Windows, Mac, and Linux" width="100%" />
</p>

<p align="center">
  Drop your files and press Convert. Pictures, videos, sound, PDFs, and tables, all on your own computer.
  <br />
  Free and open source. No uploads, no account, no ads.
</p>

<p align="center">
  <strong>The first version is on its way.</strong> There is no download yet.
</p>

<p align="center">
  <a href="https://jasperdevs.github.io/odd-converter/"><img src="assets/readme/website.svg" alt="Website" height="48" /></a>
</p>

<p align="center">
  <img src="site/public/assets/site/fit.webp" alt="A video of 66 MB is made to fit into 25 MB" width="100%" />
</p>

## Everything it does

<table>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/pictures.webp" alt="" width="100%" /><strong>Pictures</strong><br />HEIC, AVIF, WebP, JPEG XL, SVG, PSD, and camera RAW become a JPG, PNG, or whatever you need.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/video.webp" alt="" width="100%" /><strong>Videos</strong><br />MP4, MOV, MKV, WebM, AVI, WMV, and more.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/sound.webp" alt="" width="100%" /><strong>Sound</strong><br />MP3, M4A, WAV, FLAC, OGG, and Opus, or the sound of a video.</td>
  </tr>
  <tr>
    <td width="33%" valign="top"><img src="site/public/assets/site/pdf.webp" alt="" width="100%" /><strong>PDFs</strong><br />Pictures into one PDF, and a PDF into pictures or text.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/tables.webp" alt="" width="100%" /><strong>Tables and data</strong><br />Excel, CSV, and TSV, and between JSON, YAML, and TOML.</td>
    <td width="33%" valign="top"><img src="site/public/assets/site/animations.webp" alt="" width="100%" /><strong>Animations</strong><br />A GIF into a small video or a WebP, and back.</td>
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
| Documents | PDF, Markdown | PDF, HTML, Text |
| Tables | Excel, Excel 97, CSV, TSV | Excel, CSV, TSV |
| Data | JSON, YAML, TOML | JSON, YAML, TOML |

</details>

Word, PowerPoint, and e-books are left out, because the results would be bad without the app that made them.

## Command line

<p align="center">
  <img src="site/public/assets/site/commands.webp" alt="A folder and a video are converted in a terminal" width="100%" />
</p>

On Windows it is `oddconvert.exe` beside the app. On Mac and Linux it is the app itself, with the word `convert` after it.

```bash
oddconvert photo.heic --to jpg
oddconvert holiday --to webp --size 1920 --out small
oddconvert clip.mov --fit 10MB
```

<details>
<summary>All options</summary>

```
--to FORMAT          What it becomes, such as jpg, mp4 or mp3. Without it, the most likely one.
--fit SIZE           Not larger than this, such as 10MB or 500KB.
--quality LEVEL      small, good or best, or a number from 1 to 100.
--size PIXELS        The longest side of pictures, or the height of videos, such as 1080.
--out FOLDER         Where results go. Without it, beside the originals.
--remove-location    Takes out where a photo or video was taken.
--remove-details     Takes out camera, date, author and location.
--separate-pdfs      A PDF for each picture, instead of one for all.
--as-is              Copies picture and sound without changing them, if the format can hold them.
--codec NAME         h264, h265, av1 or vp9.
--graphics WHEN      auto, never or always: whether the graphics card may help.
--fps NUMBER         Pictures per second.
--no-sound           Leaves out the sound.
--sound-bitrate N    In kbit/s, such as 192.
--formats            Shows everything that can be converted.
--quiet              Only says what went wrong.
```

It ends with 0 when all went well, and with 1 when a file could not be converted. 2 means that it did not understand.

</details>

## Build from source

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) or newer.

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
