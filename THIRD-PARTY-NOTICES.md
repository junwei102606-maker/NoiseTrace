# Third-party notices

NoiseTrace itself is released under the MIT License (see `LICENSE`). It contains or is built with the components below,
which keep their own licences. Full licence texts that are longer than a paragraph are in the `licenses` folder that
ships next to this file.

| Component | Version | Licence | Copyright |
|---|---|---|---|
| .NET runtime and ASP.NET Core | 10.0 | MIT | .NET Foundation and Contributors |
| Avalonia (including Win32, Skia, Fluent theme, fonts package) | 12.2.2 | MIT | The AvaloniaUI Project |
| ANGLE (`av_libglesv2.dll`) | 2.1 | BSD-3-Clause | The ANGLE Project Authors |
| MicroCom.Runtime | 0.11.7 | MIT | Nikita Tsukanov |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Tom Deseyn |
| SkiaSharp, HarfBuzzSharp | 3.119.4, 8.3.1.3 | MIT | Xamarin, Inc., Microsoft Corporation |
| Skia, HarfBuzz and the libraries inside them | | BSD-3-Clause, Old MIT and others | see `licenses/SkiaSharp-HarfBuzzSharp-notices.txt` |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | .NET Foundation and Contributors |
| Microsoft.Extensions.*, Microsoft.Data.Sqlite, System.Management | 10.0 | MIT | Microsoft Corporation |
| SQLitePCLRaw | 2.1.14 | Apache-2.0 | SourceGear, LLC |
| SQLite | 3 | Public domain | |
| NAudio | 3.4.0 | MIT | Mark Heath |
| Concentus (Opus decoder) | 2.2.3 | BSD-3-Clause, see `licenses/Concentus.txt` | Skype Limited, Xiph.Org Foundation, CSIRO, Microsoft Corporation, Logan Stromberg and others |
| NVorbis (Vorbis decoder) | 0.10.5 | MIT | Andrew Ward |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | LibreHardwareMonitor contributors |
| PawnIO.Modules (embedded in LibreHardwareMonitorLib) | | LGPL-2.1 | namazso and contributors |
| BlackSharp.Core, DiskInfoToolkit, RAMSPDToolkit | 1.0.7, 1.1.2, 1.4.2 | MPL-2.0 | Florian K. |
| HidSharp | 2.6.4 | Apache-2.0 | James Bellinger |
| Mono.Posix.NETStandard | 1.0.0 | MIT | Microsoft Corporation, .NET Foundation and Contributors |
| Net.Codecrete.QrCodeGenerator | 3.2.1 | MIT | Manuel Bleichenbacher, Project Nayuki |
| Inter typeface | | SIL OFL 1.1 | The Inter Project Authors |
| Lucide icons | | ISC, partly MIT (Feather) | Lucide Icons and Contributors, Cole Bemis |

## Source code of the copyleft components

NoiseTrace uses these libraries unmodified. They are separate files in the application folder and can be replaced.

- LibreHardwareMonitorLib: <https://github.com/LibreHardwareMonitor/LibreHardwareMonitor>
- PawnIO.Modules: <https://github.com/namazso/PawnIO.Modules>
- BlackSharp.Core, DiskInfoToolkit, RAMSPDToolkit: <https://github.com/Blacktempel>

NoiseTrace does not contain or install the PawnIO kernel driver.

## Android app

The full licence texts are in the app itself (Info page).

| Component | Version | Licence |
|---|---|---|
| Kotlin standard library, kotlinx.coroutines | 2.5.0, 1.9.0 | Apache-2.0 |
| AndroidX Core, Activity, Lifecycle | 1.20.0, 1.13.1 | Apache-2.0 |
| Jetpack Compose (UI, Foundation, Material 3) | BOM 2026.09.00 | Apache-2.0 |
| CameraX, contains libyuv | 1.7.0 | Apache-2.0, BSD-3-Clause |
| Dagger, Guava (a few classes used by CameraX) | 2.59, 33.2.1 | Apache-2.0 |
| ZXing core | 3.6.0 | Apache-2.0 |
| Lucide icons | | ISC |

## Media formats

MP3, AAC, FLAC and most other compressed formats are decoded by Media Foundation, which is part of Windows. NoiseTrace
contains no codec for them.

## Build tools

The installer is created with Inno Setup (<https://jrsoftware.org/isinfo.php>), copyright Jordan Russell and Martijn Laan.

## MIT License

The following text applies to every component marked MIT above, with the respective copyright holder.

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
