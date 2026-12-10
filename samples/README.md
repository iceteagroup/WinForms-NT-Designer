# samples

Small apps used by tests and manual checks. They build like user projects: they import only `../Versions.props`
(winforms-nt versions), not the repository's build settings, and are not part of the solution.

- `CustomControls/`: a class library with custom controls (`Gauge`, `LabeledBox`) and a form (`SettingsForm`), used
  by the project system tests (Phase 3), which copy it to a temporary folder, edit and rebuild it.

- `Corpus/`: the round-trip corpus (Phase 4): 25 forms in the usual designer-generated shape, written
  for this project. Layout panels (`TableLayoutPanel`, `FlowLayoutPanel`, `SplitContainer`, `TabControl`), strips
  (`MenuStrip`, `ToolStrip`, `StatusStrip`, `ContextMenuStrip`), components (`Timer`, `ToolTip`, `ImageList`), a
  localizable form and resources (`.resx`), a `UserControl`, a control of the project (`Badge`), events, a CRLF file
  (`EditorForm`), hand-written statements the designer keeps (`HandEditedForm`) and uneven buttons for the layout
  commands (`LayoutForm`, Phase 5.3). The serialization tests build it,
  load every form and check the round trip; the server tests open its forms from a copy.

- `ThirdPartyControl/`: a vendor's controls (`Vendor.Gauges`), their design assembly (`Vendor.Gauges.Design`: the
  dial's designer and smart tag, a designer that fails on purpose) and an application using them (`App`), as
  `docs/EXTENDING.md` describes (Phase 6). Its design assembly references the designer's API at
  `$(WinFormsNTDesignerApiPath)` (the repository's Release build by default; tests point at their own) and is
  built with the API's analyzer at `$(WinFormsNTDesignerAnalyzersPath)` when that file exists (it targets API
  level 2 and is packed in `design/2/net10.0/` and, for designers before level folders, in `design/net10.0/`).

- `NetFrameworkControls/`: a .NET Framework 4.8 class library on the WinForms-NT package (`lib/net48`): a custom
  control (`Dial`, also an `IAsyncDisposable` from Microsoft.Bcl.AsyncInterfaces) and a form (`DialForm`). The
  project system and server tests build it and load it on the designer's .NET 10. The package is
  `WinForms-NT` `$(WinFormsNTNetFrameworkVersion)` in `packages/` (winforms-nt's `tools/pack.sh desktop-only`).

- `SlowBuild/`: a form in a project whose build waits in a child process (`SlowBuildSeconds`, 8 by default; a copy
  sets it in `SlowBuild.local.props`), for the tests of the designer during a build: progress, cancel, requests
  answered meanwhile.
