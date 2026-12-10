# packages

The local NuGet feed of the designer. `NuGet.config` maps `WinFormsNT`, `WinFormsNT.*` and `Managed.System.Drawing`
to this folder; everything else comes from nuget.org. CI and contributors build without access to the private
winforms-nt repository, and without a token.

| Package | Built from |
|---|---|
| `WinFormsNT.0.1.0-nt.20261126.6ee4a4c.nupkg` (assemblies `System.Windows.Forms` and the design assembly `System.Windows.Forms.Design`) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) `nt/alaa-classic-side-picker` @ `6ee4a4c` (`main` @ `d5411ee` and the side picker's Classic edges; local, not pushed) |
| `WinFormsNT.Win32`, `WinFormsNT.Mac`, `WinFormsNT.WebView.Mac`, `WinFormsNT.X11` (same version) | the same commit: the native backends, for editor dialogs as windows of the system |
| `WinForms-NT.1.0.0-preview.20261130.e4a1152.nupkg` (the library and the MSBuild project SDK, `samples/Corpus` only) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) `main` @ `e4a1152`, packed with its `tools/pack.sh desktop-only` |
| `WinForms-NT.1.0.0-preview.20261210.3dd177d.nupkg` (with `lib/net48`: `samples/NetFrameworkControls` only, `WinFormsNTNetFrameworkVersion`) | [iceteagroup/WinForms-NT](https://github.com/iceteagroup/WinForms-NT) `claude/project-thread-af03dl` @ `3dd177d` (.NET Framework 4.8 support, PR 17; repack from `main` once it merges), packed with its `tools/pack.sh desktop-only` |

System.Drawing.Managed is not here at this commit: winforms-nt uses `SystemDrawing-NT` `4.2.0-preview.3` from nuget.org
(unlisted, restored by its exact version). `Versions.props` names the package id (`SdmPackageId`) and its version; a
`Managed.System.Drawing` built from an SDM branch, when winforms-nt uses one, is copied here by the script.

The branch and commit are recorded in each package (`.nuspec`, `<repository branch=… commit=…>`) and in its version:
`0.1.0-nt.<commit date>.<commit>`. Only the package id and version are ours: assembly names and assembly versions are
the ones winforms-nt builds. The design surface renders on the headless platform; the Win32, Mac and X11 backends
are packaged for editor dialogs only. SDL3 and the WebView backends are not packaged.

## Updating

With read access to winforms-nt:

```bash
tools/update-winforms-nt.sh                       # the head of main
tools/update-winforms-nt.sh <branch-or-commit>    # another branch or commit
WINFORMS_NT_SOURCE=../winforms-nt tools/update-winforms-nt.sh   # a local clone at its HEAD (must be clean)
```

The script packs winforms-nt and its native backends, copies the SDM package that commit uses when it is a local one,
replaces the packages here, sets `WinFormsNTVersion`, `SdmPackageId` and `SdmVersion` in `Versions.props` and clears that version from the NuGet cache. Then
update the table above, build, run the tests and commit the packages together with `Versions.props`.
