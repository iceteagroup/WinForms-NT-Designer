; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
WFDA001 | WinFormsNT.Design | Warning | A design assembly references a stock design-time or desktop assembly
WFDA002 | WinFormsNT.Design | Warning | Native code in a design assembly
WFDA003 | WinFormsNT.Design | Warning | A [Designer] or [Editor] attribute names a type that is missing or of the wrong base
WFDA004 | WinFormsNT.Design | Warning | A [Designer] or [Editor] attribute names a type the designer cannot create
WFDA005 | WinFormsNT.Design | Warning | A member of an API level above the one the design assembly targets
WFDA006 | WinFormsNT.Design | Warning | WinFormsNTDesignerApiLevel is not an API level
