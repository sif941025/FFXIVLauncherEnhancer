# Third-party notices

## TexTools xivModdingFramework

This application directly references the TexTools `xivModdingFramework` project as a Git submodule.

- Source: https://github.com/TexTools/xivModdingFramework
- Pinned version: 3.1.1.7
- Pinned commit: `25b3ae72099c12915eb68a574d1e2b40cee0d1c9`
- License: GNU General Public License v3.0 or later (GPL-3.0-or-later)
- Upstream license file: `external/xivModdingFramework/LICENSE.txt`

The framework source and its copyright/license notices are retained in the submodule. This project links the framework directly into the Enhancer application; this distribution therefore treats the complete combined Enhancer application as GPL-3.0. The corresponding source is available from this repository when cloned with submodules:

```powershell
git clone --recurse-submodules https://github.com/sif941025/FFXIVLauncherEnhancer.git
```

## Framework NuGet dependencies

The pinned framework project declares these direct NuGet dependencies. Each package retains its own license and notices; consult the package metadata and upstream project before redistributing a modified dependency:

- DotNetZip.Original 2025.2.15
- HelixToolkit 2.25.0
- HelixToolkit.SharpDX.Core 2.25.0
- JeremyAnsel.BcnSharp 1.0.6
- JsonSubTypes 2.0.1
- MathNet.Numerics 5.0.0
- Newtonsoft.Json 13.0.3
- SharpDX 4.2.0
- SharpDX.Mathematics 4.2.0
- System.Buffers 4.5.1
- SixLabors.ImageSharp 2.1.11
- System.Data.SQLite 1.0.118
- System.Management 8.0.0
- System.Numerics.Vectors 4.5.0
- TeximpNet 1.4.3

## FFXIV game assets

Enhancer does not bundle or redistribute Square Enix game DAT, INDEX, font, or other game-resource files. The user supplies an existing FFXIV game installation and their own TTMP2 package.

