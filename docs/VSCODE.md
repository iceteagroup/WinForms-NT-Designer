# Trying the VS Code extension by hand

The CI runs the extension's tests in VS Code under xvfb and uploads the VSIX (`winforms-nt-designer-vsix` artifact).

## Locally

1. Install the .NET 10 SDK (the server and the designed project build with it).
2. `code --install-extension winforms-nt-designer.vsix`.
3. Open a folder with a WinForms NT project (for example `samples/Corpus` of this repository, with `Versions.props`,
   and `NuGet.config` beside it), open `LoginForm.cs`, and run **WinForms NT: Open in Designer**.
4. Move a control: the `.Designer.cs` file is dirty in VS Code; Ctrl+Z in the code editor undoes it and the designer
   follows (`document/reload`); Ctrl+S saves.
5. Run **WinForms NT: Convert Design to XAML**: `LoginForm.Designer.xaml` appears and `InitializeComponent` loads it.
   Type in the XAML and the designer follows; move a control and the XAML changes. **Convert Design to Code** goes back.

## Remote SSH and WSL

The extension runs on the remote side (it is a workspace extension), so it starts the server there with the remote's
`dotnet`. The webview runs locally and reaches the server through `vscode.env.asExternalUri`, which forwards the port.

1. Connect to the remote (Remote-SSH: Connect to Host…, or WSL: Connect to WSL) and install the VSIX there (Extensions
   view, … > Install from VSIX; VS Code installs it on the remote).
2. Make sure the remote has the .NET 10 SDK on its PATH.
3. Open the project folder on the remote and open a form as above. The Ports view shows the forwarded server port; the
   designer opens in the editor area.
4. Check: move a control, undo with Ctrl+Z in the code editor, save; close the window and check that the server
   process ended on the remote (`ps aux | grep winforms-nt-designer`).

## Tests

The extension's unit suite (`npm run test:unit`) covers its logic without VS Code.
