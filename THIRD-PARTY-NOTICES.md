# What OddConverter is made of

OddConverter is free software under the GNU General Public License, version 3 ([LICENSE](LICENSE)). Its source code is at https://github.com/jasperdevs/odd-converter, and each release has the code it was built from.

It includes the software below. The `licenses` folder has the longer license texts and notices.

## In the app

| What | From | License |
|---|---|---|
| [OddSnap](https://github.com/jasperdevs/odd-snap): the look, the window parts and the toolkit for Linux and macOS | jasperdevs | GPL-3.0 |
| [.NET](https://github.com/dotnet/runtime), Windows Presentation Foundation, Windows Forms, System.Text.Encoding.CodePages | .NET Foundation and contributors | MIT, see [licenses/dotnet.txt](licenses/dotnet.txt) for what is in it |
| [Magick.NET](https://github.com/dlemstra/Magick.NET) | Dirk Lemstra | Apache-2.0 |
| [ImageMagick](https://imagemagick.org) and the libraries in it, such as libheif, libde265, LibRaw, libjxl, libwebp, aom, librsvg and Little CMS | See [licenses/Magick.NET.txt](licenses/Magick.NET.txt) | ImageMagick License, LGPL-3.0, LGPL-2.1, BSD and others |
| [PDFium](https://pdfium.googlesource.com/pdfium/), built by [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) | The PDFium Authors, Benoit Blanchon | Apache-2.0, BSD, MIT and others, see [licenses/PDFium.txt](licenses/PDFium.txt) |
| [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader) | ExcelDataReader contributors | MIT |
| [Rust](https://www.rust-lang.org) and its standard library, [flate2](https://github.com/rust-lang/flate2-rs), [crc32fast](https://github.com/srijs/rust-crc32fast), [cfg-if](https://github.com/rust-lang/cfg-if) | The Rust Project and contributors, Sam Rijs, Alex Crichton | MIT |
| [zlib-rs](https://github.com/trifectatechfoundation/zlib-rs) | Trifecta Tech Foundation and contributors | Zlib, below |
| The libraries in the Rust part, among them [docxide-pdf](https://github.com/sverrejb/docxide-pdf), [lopdf](https://github.com/J-F-Liu/lopdf), [image](https://github.com/image-rs/image), [fast_image_resize](https://github.com/Cykooz/fast_image_resize) and [jpeg-encoder](https://github.com/vstroebel/jpeg-encoder) | Their contributors | MIT, Apache-2.0, BSD-3-Clause, Zlib and others. All of them with their texts are in [licenses/rust.txt](licenses/rust.txt) |
| [YamlDotNet](https://github.com/aaubry/YamlDotNet) | Antoine Aubry and contributors | MIT |
| [Tomlyn](https://github.com/xoofx/Tomlyn), [Markdig](https://github.com/xoofx/markdig) | Alexandre Mutel | BSD-2-Clause |
| [Velopack](https://github.com/velopack/velopack) | Velopack Ltd. | MIT |
| The [Rust libraries](https://github.com/velopack/velopack/blob/0.0.1298/Cargo.lock) in Velopack's updater, among them [ureq](https://github.com/algesten/ureq), [rustls](https://github.com/rustls/rustls), [ring](https://github.com/briansmith/ring), [webpki](https://github.com/rustls/webpki), [untrusted](https://github.com/briansmith/untrusted), [image](https://github.com/image-rs/image), [zip](https://github.com/zip-rs/zip2) and [zstd](https://github.com/gyscos/zstd-rs) | Their contributors, Brian Smith, Meta Platforms | MIT, Apache-2.0, ISC and BSD-3-Clause |
| [NuGet.Versioning](https://github.com/NuGet/NuGet.Client) | Microsoft Corporation | Apache-2.0, the text is in [licenses/Magick.NET.txt](licenses/Magick.NET.txt) |
| [WPF UI](https://github.com/lepoco/wpfui) (Windows) | Leszek Pomianowski and WPF UI contributors | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) and [MicroCom](https://github.com/kekekeks/MicroCom) (Linux, macOS) | The AvaloniaUI Project, Nikita Tsukanov | MIT |
| [SkiaSharp](https://github.com/mono/SkiaSharp) with Skia and HarfBuzz (Linux, macOS) | Microsoft Corporation, Google LLC, HarfBuzz contributors | MIT, BSD-3-Clause and others, see [licenses/SkiaSharp.txt](licenses/SkiaSharp.txt) |
| [AppImage runtime 20251108](https://github.com/AppImage/type2-runtime/tree/20251108), which starts the AppImage (Linux) | probonopd and contributors | MIT |
| [libfuse](https://github.com/libfuse/libfuse), [squashfuse](https://github.com/vasi/squashfuse), [musl](https://musl.libc.org), [Zstandard](https://github.com/facebook/zstd), [zlib](https://zlib.net) in that runtime (Linux) | Miklos Szeredi and contributors, Dave Vasilevsky, Rich Felker and contributors, Meta Platforms, Jean-loup Gailly and Mark Adler | LGPL-2.1, BSD-2-Clause, MIT, BSD-3-Clause, Zlib. The code and how to build it are in the repository of the runtime |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) (Linux) | Tom Deseyn | MIT |
| [Fluent System Icons](https://github.com/microsoft/fluentui-system-icons) (Linux, macOS) | Microsoft Corporation | MIT, see [licenses/FluentSystemIcons.txt](licenses/FluentSystemIcons.txt) |

## Downloaded when it is first needed

**FFmpeg** converts video and sound. It is not in the app. The first time you convert a video or a sound, OddConverter downloads it from the Python package index (files.pythonhosted.org), checks its SHA-256 and keeps it in OddConverter's own folder. OddConverter starts it as a separate program.

- License: GPL-3.0. It was configured with `--enable-gpl --enable-version3`.
- It is the unchanged file from the package [imageio-ffmpeg 0.8.2](https://pypi.org/project/imageio-ffmpeg/0.8.2/). Where those builds come from and how they are made is at https://github.com/imageio/imageio-binaries/tree/master/ffmpeg.
- Source code: https://ffmpeg.org/download.html and, for the libraries in it, https://code.videolan.org/videolan/x264, https://bitbucket.org/multicoreware/x265_git, https://aomedia.googlesource.com/aom, https://gitlab.com/AOMediaCodec/SVT-AV1, https://chromium.googlesource.com/webm/libvpx, https://gitlab.xiph.org/xiph/opus and https://lame.sourceforge.io.

FFmpeg is a trademark of Fabrice Bellard. OddConverter is not part of the FFmpeg project.

**Pandoc** converts Word, OpenDocument, EPUB, HTML and Markdown into each other. It is not in the app either. The first time you need it, OddConverter downloads it from its releases on GitHub, checks its SHA-256 and keeps it in OddConverter's own folder. OddConverter starts it as a separate program.

- License: GPL-2.0 or later. By John MacFarlane and contributors.
- It is the unchanged file of [Pandoc 3.15](https://github.com/jgm/pandoc/releases/tag/3.15), and its source code is there too.

**LibreOffice** is used for some documents when it is installed already. OddConverter does not download it.

## On the website

[Oddface](https://github.com/jasperdevs/odd-suite/tree/main/font) and [Onest](https://github.com/simpals/onest) are fonts under the SIL Open Font License 1.1. The names in the pictures of this repository are set in them too.

## MIT License

The parts above marked MIT are Copyright (c) their authors named there.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## Zlib License

zlib-rs is (C) 2024 Trifecta Tech Foundation. zlib is (C) 1995-2024 Jean-loup Gailly and Mark Adler.

This software is provided 'as-is', without any express or implied warranty. In no event will the authors be held liable for any damages arising from the use of this software.

Permission is granted to anyone to use this software for any purpose, including commercial applications, and to alter it and redistribute it freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not claim that you wrote the original software. If you use this software in a product, an acknowledgment in the product documentation would be appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.

## ISC License

ring, webpki and untrusted are Copyright 2015-2025 Brian Smith.

Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby granted, provided that the above copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

## BSD licenses

The parts above marked BSD-2-Clause or BSD-3-Clause are Copyright (c) their authors named there. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.
3. For the parts marked BSD-3-Clause: neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## Other licenses

The texts of the Apache License 2.0 and of the LGPL 2.1 are in [licenses/Magick.NET.txt](licenses/Magick.NET.txt).
