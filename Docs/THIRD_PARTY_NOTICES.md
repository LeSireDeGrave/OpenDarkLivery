# Third-party notices

OpenDarkLivery is licensed under GPL-3.0-or-later. See the [Windows x64 notices](THIRD-PARTY-NOTICES.txt), [component manifest](THIRD-PARTY-MANIFEST.json) and [application dependencies](../Preparation/ODG-Reprise/Notices/README.md).

The Studio 3D contains modified C# and GLSL ports from ArmorPaint revision
`f6b4bbe6fe6526a24308961884adb684a33f868f`. See the [original zlib notice](Licenses/ArmorPaint-license.md).

The optional Windows x64 atlas module links xatlas at
`f700c7790aaa030e794b52ba7791a05c085faf0c`. Its MIT notice is shipped beside the module.
The separate Windows x64 geometry decoder links the meshoptimizer v1.0 decoders.
Both are MIT and their copyright and permission notices accompany the build.
ODL modifies xatlas packing so that a rotated chart keeps its original winding.
The GCC 16.2.0 runtime uses the GCC Runtime Library Exception 3.1.
The statically linked MinGW-w64 runtime and winpthreads notices are shipped in
`Notices`. The system UCRT is loaded from Windows. [xatlas notice](../Preparation/ODG-Reprise/Native/Xatlas/LICENSE) · [meshoptimizer notice](../Preparation/ODG-Reprise/Native/Meshoptimizer/LICENSE.md) · [GCC exception](../Preparation/ODG-Reprise/Notices/GCC-Runtime-Exception.txt) · [MinGW-w64 runtime](../Preparation/ODG-Reprise/Notices/MinGW-w64-runtime.txt) · [winpthreads](../Preparation/ODG-Reprise/Notices/MinGW-w64-winpthreads.txt)

## Historical bootstrap runtime

NuGet metadata inspected locally; no proprietary ODG package is included.
Exact license/notice files supplied by the retained packages are preserved in Licenses/.
MIT expressions without a packaged text refer to Licenses/MIT.txt, with copyright below.

| Package | License metadata | Copyright / authors | Packaged notices |
|---|---|---|---|
| Avalonia.Angle.Windows.Natives/2.1.27548.20260419 | LICENSE | Copyright 2013-2026 © The AvaloniaUI Project | [54aff7276217-LICENSE](Licenses/54aff7276217-LICENSE) |
| Avalonia.BuildServices/11.3.2 | MIT | Copyright 2023-2025 © The AvaloniaUI Project |  |
| Avalonia.Desktop/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.Fonts.Inter/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.FreeDesktop.AtSpi/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.FreeDesktop/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.HarfBuzz/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.Native/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.Remote.Protocol/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.Skia/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.Themes.Fluent/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.Win32/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia.X11/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| Avalonia/12.1.1 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |  |
| CommunityToolkit.Mvvm/8.4.2 | MIT | (c) .NET Foundation and Contributors. All rights reserved. | [651997ef19db-License.md](Licenses/651997ef19db-License.md), [7774f8b0ab66-ThirdPartyNotices.txt](Licenses/7774f8b0ab66-ThirdPartyNotices.txt) |
| HarfBuzzSharp.NativeAssets.Linux/8.3.1.3 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.WebAssembly/8.3.1.3 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.Win32/8.3.1.3 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.macOS/8.3.1.3 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp/8.3.1.3 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt) |
| MicroCom.Runtime/0.11.6 | MIT | Copyright 2021 © Nikita Tsukanov |  |
| Newtonsoft.Json/13.0.3 | MIT | Copyright © James Newton-King 2008 | [b98a397897ff-LICENSE.md](Licenses/b98a397897ff-LICENSE.md) |
| SkiaSharp.NativeAssets.Linux/3.119.4 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.WebAssembly/3.119.4 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.Win32/3.119.4 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.macOS/3.119.4 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt), [21504c46c4c5-THIRD-PARTY-NOTICES.txt](Licenses/21504c46c4c5-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp/3.119.4 | MIT | © Microsoft Corporation. All rights reserved. | [89101e35a8c6-LICENSE.txt](Licenses/89101e35a8c6-LICENSE.txt) |
| Tmds.DBus.Protocol/0.94.1 | MIT | Tom Deseyn |  |

ANGLE: BSD three-clause text is preserved in its packaged LICENSE.
