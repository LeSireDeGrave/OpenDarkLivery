# Third-party notices

The [permanent licence policy](POLITIQUE-LICENCES.md) applies to all ODL code,
dependencies, extensions and assets. OpenDarkLivery remains GPL-3.0-or-later.

The current application lists its packages and notices in [Candidate dependencies](../Preparation/ODG-Reprise/Notices/README.md).
The [Windows x64 SBOM](ODL-RELEASE-018-WIN-X64.cdx.json) records the exact
direct and transitive NuGet packages checked against the candidate lock file.
The [consolidation audit](ODL-GIT-CONSOLIDATION-004.md) records the source
publication scope and the separate laboratory inventories.

The Studio 3D contains modified C# and GLSL ports from ArmorPaint revision
`f6b4bbe6fe6526a24308961884adb684a33f868f`. See the [source inventory](ODL-3D-ARMORPAINT-001.md)
and the [original zlib notice](Licenses/ArmorPaint-license.md).

The optional Windows x64 atlas module links xatlas at
`f700c7790aaa030e794b52ba7791a05c085faf0c`. Its MIT notice is shipped beside the module.
The separate Windows x64 geometry decoder links the meshoptimizer v1.0 decoders.
Both are MIT and their copyright and permission notices accompany the build.
ODL modifies xatlas packing so that a rotated chart keeps its original winding.
The GCC 16.2.0 runtime uses the GCC Runtime Library Exception 3.1.
The statically linked MinGW-w64 runtime and winpthreads notices are shipped in
`Notices`. The system UCRT is loaded from Windows. [xatlas notice](../Preparation/ODG-Reprise/Native/Xatlas/LICENSE) · [meshoptimizer notice](../Preparation/ODG-Reprise/Native/Meshoptimizer/LICENSE.md) · [GCC exception](../Preparation/ODG-Reprise/Notices/GCC-Runtime-Exception.txt) · [MinGW-w64 runtime](../Preparation/ODG-Reprise/Notices/MinGW-w64-runtime.txt) · [winpthreads](../Preparation/ODG-Reprise/Notices/MinGW-w64-winpthreads.txt)

## Optional tools and qualification assets

| Component | Use and provenance |
|---|---|
| COLMAP | External structure-from-motion and stereo. COLMAP uses BSD-3-Clause and its binaries may include separately licensed dependencies. [COLMAP licence](https://github.com/colmap/colmap/blob/main/doc/license.rst) |
| Open3D | External Poisson, Delaunay and Ball Pivoting comparisons. Open3D uses MIT. [Open3D licence](https://github.com/isl-org/Open3D/blob/main/LICENSE) |
| xatlas Python | MIT Python bindings, version 0.0.11, used for the earlier optional CLI recipe. [Automobile atlas recipe](ODL-LIBRECORSA-001.md) |
| LibreCorsa | Official AGPL-3.0-or-later validation and projection tools run locally at the referenced revision. The third-party model and guide data retain their separate CC BY 4.0 attribution. [Recipe and credits](ODL-LIBRECORSA-001.md) |
| TRELLIS, TripoSR, DINO and FlexiCubes | Local experiments and reviewed candidates. Code, checkpoint terms and native runtime components are identified separately. Model checkpoints, Python environments and CUDA libraries stay outside the source publication and Windows product. [017 laboratory inventory](ODL-3D-HYBRID-017.cdx.json) · [Laboratory supplement](ODL-3D-LAB-016-018.cdx.json) |
| Depth Anything V2 Small | Optional local inference. The Small checkpoint and the pinned ONNX conversion use Apache-2.0. Other checkpoints have separate terms. The model files remain in the local runtime. [Model sources and hashes](ODL-AUTOMESH-008.md), [upstream](https://github.com/DepthAnything/Depth-Anything-V2), [ONNX conversion](https://huggingface.co/onnx-community/depth-anything-v2-small-ONNX) |
| ONNX Runtime and DirectML | Optional inference providers. The bundled local packages retain their upstream notices. [ONNX Runtime licence](https://github.com/microsoft/onnxruntime/blob/main/LICENSE), [provider documentation](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html) |
| FFmpeg and Blender | Optional external programs. FFmpeg licensing depends on the selected build and codec configuration. The ODL Connect extension carries its own licence text. [FFmpeg licensing](https://ffmpeg.org/legal.html), [Blender licensing](https://www.blender.org/about/license/), [ODL Connect](../Extensions/ODLConnect/LICENSE) |
| Khronos Car Concept and vinish.dev automobiles | External qualification references with attribution. Model Finder retains source and licence metadata in the local library. [Car Concept licence](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/main/Models/CarConcept/LICENSE.md), [vinish.dev catalogue](https://vinish.dev/free-3d-models/racing), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |

Vehicle models and templates are obtained separately under their own author or
publisher terms. The source repository contains the integration code and
notices.

AutoMesh 010 reuses the three attributed vinish.dev qualification references
**Boxy Off-Roader**, **Executive Sedan** and **GT Race Car**. AutoMesh 011 uses
**GT Race Car** by vinish.dev as the measurement reference. Keep the model
attribution and the CC BY 4.0 notice with any separately distributed material
that includes the licensed reference or an adaptation. [Model sources and
qualification](ODL-3D-FORM-011.md) · [vinish.dev road cars](https://vinish.dev/free-3d-models/realistic-cars) ·
[vinish.dev race cars](https://vinish.dev/free-3d-models/racing) ·
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

The Peugeot 306 II Maxi Kit Car Body template used for the Rally recipe came
from the installed simulator. The template and associated game assets stay
with their authorised local installation. [Rally integration and template
provenance](ODL-3D-AUTONOMIE-010.md)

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
