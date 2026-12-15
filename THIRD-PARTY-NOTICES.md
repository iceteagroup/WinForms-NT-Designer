# Third-party notices

This project includes, or is derived from, the third-party components listed
below. Each entry names the origin, the license, and which files are affected.
Third-party source files keep their original license headers. Nothing is copied from dotnet/winforms
.

No third-party source code has been copied into this repository yet. The designer uses the components below
through NuGet packages from nuget.org.

npm packages (`shared/package.json`, `tests/e2e/package.json`) are development tools only (TypeScript, esbuild,
vitest, vite, Playwright, pngjs); the web client bundle contains no third-party code.

## K4os.Compression.LZ4 (NuGet package)

- Origin: https://github.com/MiloszKrajewski/K4os.Compression.LZ4, version 1.3.8
- License: MIT, Copyright (c) 2017 Milosz Krajewski
- Use: LZ4 block compression of frames in the server (`Streaming/FrameCompressor.cs`) and of the fixture in
  `tools/ProtocolGen`; referenced as a package, no code copied. The TypeScript decoder (`shared/protocol-ts/src/lz4.ts`)
  is written for this project from the public LZ4 block format description.

## ModelContextProtocol C# SDK (NuGet packages)

- Origin: https://github.com/modelcontextprotocol/csharp-sdk, packages ModelContextProtocol.AspNetCore,
  ModelContextProtocol.Core and ModelContextProtocol, version 2.4.0
- License: Apache-2.0, © Model Context Protocol a Series of LF Projects, LLC.
- Use: the MCP endpoint of the server (`src/WinFormsNT.Designer.Server/Mcp`, `--mcp`) and the MCP client of
  `McpTests`; referenced as packages, no code copied. It brings Microsoft.Extensions.AI.Abstractions 10.11.0 (MIT,
  © Microsoft Corporation).

## Microsoft.CodeAnalysis.CSharp (Roslyn, NuGet package)

- Origin: https://github.com/dotnet/roslyn, package version 5.9.0 (with Microsoft.CodeAnalysis.Common)
- License: MIT, Copyright (c) .NET Foundation and Contributors
- Use: parsing designer files in `src/WinFormsNT.Designer.Serialization`; referenced as a package, no code copied.

## Microsoft.CodeAnalysis.PublicApiAnalyzers (NuGet package, build time only)

- Origin: https://github.com/dotnet/roslyn (PublicApiAnalyzers), package version 5.6.0
- License: MIT, Copyright (c) .NET Foundation and Contributors
- Use: checks the public API of `src/WinFormsNT.Designer.Extensibility` against `PublicAPI.*.txt` at build time; not shipped.

## Microsoft.CodeAnalysis.CSharp (Roslyn) 4.14.0, for the vendor analyzer (NuGet package, build time only)

- Origin: https://github.com/dotnet/roslyn, package version 4.14.0 (with Microsoft.CodeAnalysis.Common)
- License: MIT, Copyright (c) .NET Foundation and Contributors
- Use: `src/WinFormsNT.Designer.Extensibility.Analyzers` is compiled against it (an older version than the designer's, so that
  vendors' compilers load the analyzer); the compiler provides it, it is not shipped.

## Microsoft.CodeAnalysis.CSharp.Analyzer.Testing, Microsoft.CodeAnalysis.CSharp.Workspaces (NuGet packages, tests only)

- Origin: https://github.com/dotnet/roslyn-sdk (Analyzer.Testing, package version 1.1.4) and
  https://github.com/dotnet/roslyn (Workspaces, package version 4.14.0), with their dependencies (among them NuGet's
  client libraries, DiffPlex and System.Security.Cryptography.Pkcs, pinned to 9.0.23)
- License: MIT, Copyright (c) .NET Foundation and Contributors (DiffPlex: Apache-2.0; NuGet's libraries: Apache-2.0)
- Use: `tests/WinFormsNT.Designer.Extensibility.Analyzers.Tests` runs the vendor analyzer on test sources; not shipped.

## Microsoft.Web.WebView2 (NuGet package, redistributed in the Visual Studio extension)

- Origin: https://www.nuget.org/packages/Microsoft.Web.WebView2, version 1.0.2592.51
- License: BSD-3-Clause-style WebView2 SDK license, Copyright (C) Microsoft Corporation
- Use: the Visual Studio extension's designer and tool windows (`hosts/visualstudio`); `pack-vsix.py` puts
  `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Wpf.dll` and `WebView2Loader.dll` into the VSIX. No code
  copied.

## Visual Studio SDK (NuGet packages, build time only)

- Origin: https://www.nuget.org/packages/Microsoft.VisualStudio.SDK (17.10.40171),
  Microsoft.VisualStudio.ProjectSystem (17.9.380) and Microsoft.VSSDK.BuildTools (17.10.2185)
- License: Microsoft Visual Studio SDK license terms, Copyright (c) Microsoft Corporation
- Use: the Visual Studio extension compiles against the SDK's reference assemblies (`ExcludeAssets="runtime"`: none is
  shipped; Visual Studio provides them), and a Windows build runs the build tools' VSCT compiler on
  `vsix/Commands.vsct`. Not shipped.

## winforms-nt (binary packages)

- Origin: https://github.com/iceteagroup/WinForms-NT, the IceTeaGroup.WinForms-NT package on nuget.org (`Versions.props`)
- License: MIT (Ice Tea Group LLC file headers); it contains source code from dotnet/winforms (below)
- Files: none in this repository (restored from nuget.org). The designer and its extensions ship none of it: the
  server loads the winforms-nt of the project it opens, from that project's restore

## dotnet/winforms (inside winforms-nt only)

- Origin: https://github.com/dotnet/winforms at commit `a3dfb370fc259cd36f5a04d2250df506e8c2a239`
- License: MIT, Copyright (c) .NET Foundation and Contributors
- Files: compiled into the IceTeaGroup.WinForms-NT package (part of winforms-nt). The designer contains none of it.

## Selawik font (inside winforms-nt)

- Origin: https://github.com/microsoft/Selawik, embedded in winforms-nt's `System.Windows.Forms` assembly
- License: SIL Open Font License 1.1
- Files: embedded in the IceTeaGroup.WinForms-NT package

## System.Drawing.Managed (binary package)

- Origin: https://github.com/iceteagrouplab/System.Drawing.Managed, the IceTeaGroup.SystemDrawing-NT package on nuget.org (a dependency of IceTeaGroup.WinForms-NT)
- Owner: Ice Tea Group LLC
- License: MIT
- Files: none in this repository (restored from nuget.org)

<!--
Template for new entries:

## <Component name>

- Origin: <repository URL> at commit <sha>
- License: <SPDX id>
- Files: <paths in this repo>

<full license text>
-->
