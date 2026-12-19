// Tools > Options > WinForms NT Designer > General (Phase 12). Every option applies at once:
// the package hears Applied and restarts the servers an option concerns, or tells the open designers.
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>The designer server's log levels (its <c>--log-level</c>).</summary>
    public enum DesignerLogLevel
    {
        Trace,
        Debug,
        Information,
        Warning,
        Error,
        None,
    }

    [Guid(Guids.OptionsPage)]
    public sealed class DesignerOptions : DialogPage
    {
        private int _gridSize = 8;

        [Category("Copilot")]
        [DisplayName("Serve the MCP tools")]
        [Description("The designer servers serve the MCP tools (Copilot edits the open forms through the designer). A change restarts the running designer servers; unsaved changes stay in the editors.")]
        [DefaultValue(true)]
        public bool ServeMcp { get; set; } = true;

        [Category("Copilot")]
        [DisplayName("Register with Copilot")]
        [Description("Adds the designer's MCP launcher (winforms-nt-designer-mcp) to %USERPROFILE%\\.mcp.json, which Copilot in Visual Studio reads for every solution, and to the user config of the other agents found (Claude Code, Copilot CLI, Cursor, Gemini CLI, Codex). It also installs the winforms-nt agent skill (how to build WinForms NT apps) in the user skills folders of Claude Code, Copilot and the other agents found, and, for Claude Code and Copilot, a rule that applies to .Designer.cs files: change forms with the designer's tools, not by editing the file. The launcher reaches the designer the user works in; the entry holds no port or token.")]
        [DefaultValue(true)]
        public bool RegisterWithCopilot { get; set; } = true;

        [Category("Startup")]
        [DisplayName("Start with the solution")]
        [Description("Starts the designer servers of the solution's projects with forms when it opens: the first form opens faster, and Copilot has the tools before a designer is open.")]
        [DefaultValue(true)]
        public bool StartWithSolution { get; set; } = true;

        [Category("Startup")]
        [DisplayName("Server start timeout (seconds)")]
        [Description("How long a designer server may take to start listening (it builds the project afterwards); a server that does not answer in time is stopped and the designer offers to restart it. Used by the next start.")]
        [DefaultValue(60)]
        public int StartTimeoutSeconds { get; set; } = 60;

        [Category("Diagnostics")]
        [DisplayName("Log level")]
        [Description("How much the designer servers log (to the WinForms NT Designer output pane, and to the log file when there is one). Trace and Debug log much more, and may log names and values of the forms' code, which the other levels never do. A change restarts the running designer servers; unsaved changes stay in the editors.")]
        [DefaultValue(DesignerLogLevel.Information)]
        public DesignerLogLevel LogLevel { get; set; } = DesignerLogLevel.Information;

        [Category("Diagnostics")]
        [DisplayName("Log file")]
        [Description("A full path in a folder that exists (as C:\\logs\\designer.log; environment variables as %TEMP% are expanded) the designer servers also write their log to, or empty for none. Each project's server writes its own file, with the project's name and a short hash of its path before the extension (designer.MyApp-1a2b3c4d.log). A change restarts the running designer servers.")]
        [DefaultValue("")]
        public string LogFile { get; set; } = "";

        [Category("Designer")]
        [DisplayName("Grid size")]
        [Description("The grid's step in pixels of the form (2 to 200), used with Snap to grid. Applies to the open designers at once.")]
        [DefaultValue(8)]
        public int GridSize
        {
            get => _gridSize;
            set => _gridSize = Math.Max(2, Math.Min(200, value));
        }

        [Category("Designer")]
        [DisplayName("Snap to grid")]
        [Description("Moves and resizes snap to the grid (the designers' Snap to Grid command follows this option). Off: snap lines guide a drag. Applies to the open designers at once.")]
        [DefaultValue(false)]
        public bool SnapToGrid { get; set; }

        [Category("Designer")]
        [DisplayName("Write modern C#")]
        [Description("The code the designer adds or rewrites in a .Designer.cs file uses target-typed new() (button1 = new();), method group event handlers (button1.Click += button1_Click;) and collection expressions, where the project's LangVersion has them. False: Visual Studio's classic style (new System.EventHandler(...)). Either style is read, and lines the designer does not touch stay as written. Applies to the open designers at once.")]
        [DefaultValue(true)]
        public bool ModernCode { get; set; } = true;

        /// <summary>The user applied the page (OK in Tools > Options): on the UI thread.</summary>
        internal event EventHandler? Applied;

        protected override void OnApply(PageApplyEventArgs e)
        {
            base.OnApply(e);
            if (e.ApplyBehavior == ApplyKind.Apply)
            {
                Applied?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}
