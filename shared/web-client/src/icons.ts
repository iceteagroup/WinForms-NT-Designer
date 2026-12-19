// Toolbox and outline icons: a small set drawn for this designer (16 x 16, SVG), one per standard control and
// component, and a generic control or component for the rest (custom controls, vendors'). The body takes the theme's
// text color (currentColor) and one part the product colour, --nt-accent (WinForms NT blue), so the toolbox says
// which designer is open; on a selection's fill and in forced colors the accent is the text color too (styles.css).

/** One icon: SVG elements as markup, on a 16 x 16 grid. "A" marks the part that stands out (the product colour), "C" currentColor. */
const shapes: Record<string, string> = {
  Button: '<rect x="1.5" y="4.5" width="13" height="7" rx="1.5" fill="none" stroke="C"/><rect x="5" y="7.5" width="6" height="1" fill="A"/>',
  CheckBox: '<rect x="1.5" y="4.5" width="7" height="7" fill="none" stroke="C"/><path d="M3 8l1.8 1.8L7.5 6" fill="none" stroke="A" stroke-width="1.4"/><rect x="10" y="7.5" width="5" height="1" fill="C"/>',
  RadioButton: '<circle cx="5" cy="8" r="3.5" fill="none" stroke="C"/><circle cx="5" cy="8" r="1.6" fill="A"/><rect x="10" y="7.5" width="5" height="1" fill="C"/>',
  Label: '<path d="M3 13L7 3h2l4 10h-2l-1-2.6H6L5 13z M6.6 8.6h2.8L8 5z" fill="C"/>',
  LinkLabel: '<path d="M3 11L6 3h1.6l3 8H9l-.7-2H5.4L4.7 11z M5.9 7.6h1.9L6.8 5z" fill="A"/><rect x="2" y="13" width="12" height="1" fill="A"/>',
  TextBox: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><rect x="4" y="6" width="1" height="4" fill="A"/>',
  MaskedTextBox: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><path d="M4 8h1M7 8h1M10 8h1" stroke="A" stroke-width="2"/>',
  RichTextBox: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><path d="M4 5h8M4 8h6M4 11h7" stroke="A"/>',
  ComboBox: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><rect x="10.5" y="4.5" width="4" height="7" fill="none" stroke="C"/><path d="M11.3 7l1.2 1.5L13.7 7" fill="none" stroke="A"/>',
  ListBox: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><rect x="3" y="4" width="10" height="2" fill="A"/><path d="M3 8.5h10M3 11.5h10" stroke="C"/>',
  CheckedListBox: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><path d="M3 5l1 1 2-2.2" fill="none" stroke="A"/><path d="M8 5h5M8 10h5" stroke="C"/><rect x="3.5" y="8.5" width="2.5" height="2.5" fill="none" stroke="C"/>',
  ListView: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><rect x="3" y="3.5" width="3" height="3" fill="A"/><rect x="9" y="3.5" width="3" height="3" fill="A"/><rect x="3" y="9.5" width="3" height="3" fill="A"/><rect x="9" y="9.5" width="3" height="3" fill="A"/>',
  TreeView: '<path d="M3 2v11M3 6h4M3 11h4" fill="none" stroke="C"/><rect x="7.5" y="4.5" width="6" height="3" fill="A"/><rect x="7.5" y="9.5" width="6" height="3" fill="A"/><rect x="1.5" y="1" width="3" height="2" fill="C"/>',
  DataGridView: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C"/><rect x="2" y="3" width="12" height="2.5" fill="A"/><path d="M1.5 8.5h13M1.5 11h13M6 3v10M10.5 3v10" stroke="C"/>',
  PictureBox: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C"/><path d="M3 12l3.5-4.5 2.5 3 1.5-1.5 2.5 3z" fill="A"/><circle cx="11" cy="5.5" r="1.3" fill="C"/>',
  ProgressBar: '<rect x="1.5" y="5.5" width="13" height="5" fill="none" stroke="C"/><rect x="3" y="7" width="7" height="2" fill="A"/>',
  TrackBar: '<path d="M1.5 8h13" stroke="C"/><path d="M6.5 4h3v6l-1.5 2-1.5-2z" fill="A"/><path d="M2 12v1.5M5 12v1.5M8 12v1.5M11 12v1.5M14 12v1.5" stroke="C"/>',
  NumericUpDown: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><path d="M10.5 4.5v7M10.5 8h4M11.5 7l1-1 1 1M11.5 9l1 1 1-1" fill="none" stroke="C"/><path d="M3.5 6.5h2v3" fill="none" stroke="A"/>',
  DomainUpDown: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><path d="M10.5 4.5v7M10.5 8h4M11.5 7l1-1 1 1M11.5 9l1 1 1-1" fill="none" stroke="C"/><path d="M3.5 8h4" stroke="A"/>',
  DateTimePicker: '<rect x="1.5" y="3.5" width="13" height="10" fill="none" stroke="C"/><rect x="2" y="4" width="12" height="2.5" fill="A"/><path d="M4 9h2M7 9h2M10 9h2M4 11.5h2M7 11.5h2" stroke="C"/>',
  MonthCalendar: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><rect x="2" y="2" width="12" height="3" fill="A"/><path d="M4 7.5h1.5M7.3 7.5h1.5M10.5 7.5h1.5M4 10h1.5M7.3 10h1.5M10.5 10h1.5M4 12.5h1.5" stroke="C" stroke-width="1.2"/>',
  HScrollBar: '<rect x="1.5" y="5.5" width="13" height="5" fill="none" stroke="C"/><rect x="5" y="6.5" width="4" height="3" fill="A"/>',
  VScrollBar: '<rect x="5.5" y="1.5" width="5" height="13" fill="none" stroke="C"/><rect x="6.5" y="5" width="3" height="4" fill="A"/>',
  GroupBox: '<path d="M5 3.5H1.5v10h13v-10H11" fill="none" stroke="C"/><rect x="5.5" y="3" width="5" height="1" fill="A"/>',
  Panel: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C" stroke-dasharray="2 1"/><rect x="4" y="5" width="8" height="6" fill="A" opacity=".35"/>',
  FlowLayoutPanel: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C"/><rect x="3" y="4" width="3" height="3" fill="A"/><rect x="7" y="4" width="3" height="3" fill="A"/><rect x="3" y="9" width="3" height="3" fill="A"/><path d="M11 5.5h2.5" stroke="C"/>',
  TableLayoutPanel: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><path d="M1.5 6h13M1.5 10.5h13M6 1.5v13M10.5 1.5v13" stroke="C"/><rect x="6.5" y="6.5" width="3.5" height="3.5" fill="A"/>',
  SplitContainer: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C"/><rect x="7" y="3" width="2" height="10" fill="A"/>',
  TabControl: '<path d="M1.5 5.5h13v8h-13zM1.5 5.5v-3h5v3M6.5 3.5h4v2" fill="none" stroke="C"/><rect x="2" y="3" width="4" height="2.5" fill="A"/>',
  TabPage: '<path d="M1.5 5.5h13v8h-13zM1.5 5.5v-3h5v3" fill="none" stroke="C"/><rect x="2" y="3" width="4" height="2.5" fill="A"/>',
  MenuStrip: '<rect x="1.5" y="2.5" width="13" height="4" fill="none" stroke="C"/><path d="M3 4.5h3M8 4.5h3" stroke="A"/><path d="M3.5 6.5v6.5h7v-6.5" fill="none" stroke="C"/><path d="M5 9h4M5 11h3" stroke="C"/>',
  ToolStrip: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><rect x="3" y="6" width="3" height="4" fill="A"/><rect x="7" y="6" width="3" height="4" fill="A"/><path d="M11.5 6v4" stroke="C"/>',
  StatusStrip: '<rect x="1.5" y="9.5" width="13" height="4" fill="none" stroke="C"/><path d="M3 11.5h5" stroke="A"/><path d="M1.5 2.5h13v7" fill="none" stroke="C" stroke-dasharray="2 1"/>',
  ContextMenuStrip: '<rect x="4.5" y="2.5" width="9" height="11" fill="none" stroke="C"/><rect x="5" y="4" width="8" height="2" fill="A"/><path d="M6 8.5h6M6 11h5" stroke="C"/><path d="M1 1l3 3" stroke="C"/>',
  ToolStripMenuItem: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><path d="M3.5 8h7" stroke="A"/>',
  ToolStripButton: '<rect x="3.5" y="3.5" width="9" height="9" rx="1" fill="none" stroke="C"/><rect x="6" y="6" width="4" height="4" fill="A"/>',
  ToolStripSeparator: '<path d="M8 2v12" stroke="C"/>',
  ToolStripStatusLabel: '<path d="M2 11.5h8" stroke="A" stroke-width="2"/><rect x="1.5" y="9.5" width="13" height="4" fill="none" stroke="C"/>',
  Timer: '<circle cx="8" cy="9" r="5.5" fill="none" stroke="C"/><path d="M8 9V5.5M8 9l2.5 1.5" stroke="A" stroke-width="1.4"/><path d="M6.5 2h3" stroke="C"/>',
  ToolTip: '<path d="M1.5 2.5h13v8h-7l-3 3v-3h-3z" fill="none" stroke="C"/><path d="M4 5.5h8M4 8h5" stroke="A"/>',
  ImageList: '<rect x="1.5" y="3.5" width="10" height="9" fill="none" stroke="C"/><rect x="4.5" y="1.5" width="10" height="9" fill="none" stroke="C"/><path d="M3 11l2.5-3 2 2 1.5-1.5 2 2.5z" fill="A"/>',
  ErrorProvider: '<circle cx="8" cy="8" r="6" fill="A"/><path d="M8 4.5v4.5M8 10.5v1.2" stroke="#fff" stroke-width="1.6"/>',
  HelpProvider: '<circle cx="8" cy="8" r="6" fill="none" stroke="C"/><path d="M6 6.3a2 2 0 1 1 2.6 1.9c-.5.2-.6.6-.6 1.2M8 11v1" fill="none" stroke="A" stroke-width="1.4"/>',
  NotifyIcon: '<rect x="1.5" y="9.5" width="13" height="4" fill="none" stroke="C"/><rect x="10" y="10.5" width="2.5" height="2" fill="A"/><path d="M11.2 9V5" stroke="C"/>',
  BindingSource: '<ellipse cx="8" cy="4" rx="5.5" ry="2" fill="none" stroke="C"/><path d="M2.5 4v8c0 1.1 2.5 2 5.5 2s5.5-.9 5.5-2V4" fill="none" stroke="C"/><path d="M5 9h6" stroke="A" stroke-width="1.4"/>',
  BindingNavigator: '<rect x="1.5" y="4.5" width="13" height="7" fill="none" stroke="C"/><path d="M5 6l-2 2 2 2M11 6l2 2-2 2" fill="none" stroke="A"/><path d="M6.5 8h3" stroke="C"/>',
  ColorDialog: '<circle cx="5.5" cy="6" r="3" fill="A"/><circle cx="10.5" cy="6" r="3" fill="none" stroke="C"/><circle cx="8" cy="10.5" r="3" fill="none" stroke="C"/>',
  FontDialog: '<path d="M2 13L5.5 3h1.4L10.4 13H8.8L8 10.5H4.4L3.6 13z M4.9 9h2.6L6.2 5.2z" fill="C"/><path d="M11 13V7.5h3" fill="none" stroke="A" stroke-width="1.4"/>',
  OpenFileDialog: '<path d="M1.5 4.5h4l1.5 1.5h7.5v7.5h-13z" fill="none" stroke="C"/><path d="M8 12V8M6.5 9.5L8 8l1.5 1.5" fill="none" stroke="A"/>',
  SaveFileDialog: '<rect x="2.5" y="2.5" width="11" height="11" fill="none" stroke="C"/><rect x="5" y="2.5" width="6" height="4" fill="A"/><rect x="5" y="9" width="6" height="4.5" fill="none" stroke="C"/>',
  FolderBrowserDialog: '<path d="M1.5 4.5h4l1.5 1.5h7.5v7.5h-13z" fill="none" stroke="C"/><path d="M1.5 7.5h13" stroke="A"/>',
  // winforms-nt's Modern controls ([Category("Modern")]). Those MAUI NT also has are MAUI NT's designer's drawings
  // (shared/web-client/src/icons.ts there, its MODERN_CONTROLS), with its line (1.1 wide, round ends), so the
  // designers match: a Stepper is its ProgressStepper, a Timeline its ActivityTimeline. The others in the same manner.
  KpiPanel: '<rect x="1.5" y="2.5" width="13" height="11" rx="1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M4 6h5" stroke-width="2" fill="none" stroke="C" stroke-linecap="round" stroke-linejoin="round"/><path d="m4 11 2.5-2 2 1.5L12 7" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  ChartView: '<path d="M2 2v12h12" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="4.5" y="8" width="2" height="5" fill="A" stroke="none"/><rect x="8" y="5" width="2" height="8" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="11.5" y="9.5" width="2" height="3.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  Sparkline: '<path d="m1.5 11 3-4 3 3 3-6 3 3" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="13.5" cy="7" r="1" fill="C" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  RadialGauge: '<path d="M2.5 11.5a5.5 5.5 0 1 1 11 0" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="m8 11.5 3-4" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="8" cy="11.5" r=".9" fill="C" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  MeterBar: '<rect x="1.5" y="6" width="13" height="4" rx="2" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M3.5 8h6" stroke-width="2" fill="none" stroke="A" stroke-linecap="round" stroke-linejoin="round"/><path d="M11.5 4.5v7" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  Stepper: '<path d="M4.5 8h2M9.5 8h2" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="3" cy="8" r="1.5" fill="A" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="8" cy="8" r="1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="13" cy="8" r="1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  HeatmapCalendar: '<rect x="1.5" y="1.5" width="3.5" height="3.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6.25" y="1.5" width="3.5" height="3.5" fill="A" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="11" y="1.5" width="3.5" height="3.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="1.5" y="6.25" width="3.5" height="3.5" fill="A" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6.25" y="6.25" width="3.5" height="3.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="11" y="6.25" width="3.5" height="3.5" fill="C" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="1.5" y="11" width="3.5" height="3.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6.25" y="11" width="3.5" height="3.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="11" y="11" width="3.5" height="3.5" fill="A" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  ChipLabel: '<rect x="1.5" y="5" width="13" height="6" rx="3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="4.5" cy="8" r="1" fill="A" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="m10.3 6.8 2.4 2.4m0-2.4-2.4 2.4" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  ChipGroup: '<rect x="1.5" y="2.5" width="6" height="4" rx="2" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="8.5" y="2.5" width="6" height="4" rx="2" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="1.5" y="9.5" width="8" height="4" rx="2" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  Avatar: '<circle cx="8" cy="8" r="6.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="8" cy="6.5" r="2" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M4.5 12.5c.8-1.6 2-2.3 3.5-2.3s2.7.7 3.5 2.3" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  EmptyState: '<rect x="1.5" y="2.5" width="13" height="11" rx="1.5" stroke-dasharray="2 1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="8" cy="7" r="2" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M5.5 11h5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  AvatarGroup: '<circle cx="4.5" cy="8" r="3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="8" cy="8" r="3" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="11.5" cy="8" r="3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  SegmentedButton: '<rect x="1.5" y="4.5" width="13" height="7" rx="1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M5.8 4.5v7M10.2 4.5v7" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6.3" y="5.5" width="3.4" height="5" fill="A" stroke="none"/>',
  Timeline: '<path d="M4 2.5v11" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="4" cy="4" r="1.3" fill="A" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="4" cy="8" r="1.3" fill="C" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="4" cy="12" r="1.3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M7 4h6M7 8h5M7 12h4" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  MediaPlayerView: '<rect x="1.5" y="2.5" width="13" height="11" rx="1" fill="none" stroke="C"/><path d="M6.5 5.5v5l4-2.5z" fill="A"/>',
  SchedulerView: '<rect x="1.5" y="2.5" width="13" height="12" rx="1" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M1.5 5.5h13M6 5.5v9M10.5 5.5v9" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6.5" y="7.5" width="3.5" height="3" fill="A" stroke="none"/>',
  ActionCard: '<rect x="1.5" y="2" width="13" height="12" rx="1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M4 5h8M4 7.5h5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="8" y="10" width="4.5" height="2" rx=".8" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  ActionCardList: '<rect x="1.5" y="1.5" width="13" height="4" rx="1" fill="none" stroke="C"/><rect x="1.5" y="6.5" width="13" height="4" rx="1" fill="none" stroke="A"/><path d="M1.5 13.5h13" stroke="C"/>',
  ApprovalTrail: '<path d="M5.5 8h1M9.5 8h1" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="3.5" cy="8" r="2" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="m2.6 8 .7.7 1.2-1.3" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="8" cy="8" r="1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><circle cx="12.5" cy="8" r="2" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  CommandPalette: '<rect x="1.5" y="1.5" width="13" height="13" rx="1" fill="none" stroke="C"/><path d="M1.5 5.5h13M3.5 11.5h7" stroke="C"/><path d="M3.5 3.5h1" stroke="A"/><rect x="3" y="7" width="10" height="2" fill="A"/>',
  DiffViewer: '<rect x="1.5" y="2" width="6" height="12" rx=".5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="8.5" y="2" width="6" height="12" rx=".5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M3 5h3M10 5h3M3 9h3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M11.5 7.5v3M10 9h3" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  DropZone: '<rect x="1.5" y="1.5" width="13" height="13" rx="1.5" stroke-dasharray="2 1.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M8 4.5v6M5.5 8 8 10.5 10.5 8" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  GanttView: '<path d="M2 2v12" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="3.5" y="3" width="5" height="2.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6" y="6.8" width="6" height="2.5" fill="A" stroke="none"/><rect x="9" y="10.5" width="5" height="2.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  KanbanBoard: '<path d="M5.5 2v12M10.5 2v12" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="1.5" y="3" width="3" height="2.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="1.5" y="6.5" width="3" height="2.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="6.5" y="3" width="3" height="2.5" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="11.5" y="3" width="3" height="2.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="11.5" y="6.5" width="3" height="2.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  MapView: '<path d="m1.5 4 4-1.5 5 1.5 4-1.5V12l-4 1.5-5-1.5-4 1.5z" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M5.5 2.5V12M10.5 4v9.5" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M8 10S6.2 8.3 6.2 7.1a1.8 1.8 0 0 1 3.6 0C9.8 8.3 8 10 8 10z" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  OrgChart: '<rect x="6" y="1.5" width="4" height="3" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="1.5" y="11" width="4" height="3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><rect x="10.5" y="11" width="4" height="3" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M8 4.5v3M3.5 11V7.5h9V11" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  QueryBuilder: '<path d="M2 2.5h12L9.5 8v4.5l-3 1.5V8z" fill="none" stroke="C" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/><path d="M4.5 5h7" fill="none" stroke="A" stroke-width="1.1" stroke-linecap="round" stroke-linejoin="round"/>',
  // Generic: a control (a window with a frame) and a component (a gear-like block), for types without their own icon.
  Control: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C"/><rect x="2" y="3" width="12" height="2" fill="A"/>',
  Component: '<rect x="3.5" y="3.5" width="9" height="9" fill="none" stroke="C"/><path d="M8 1v2.5M8 12.5V15M1 8h2.5M12.5 8H15" stroke="C"/><rect x="6" y="6" width="4" height="4" fill="A"/>',
  Form: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><rect x="2" y="2" width="12" height="2.5" fill="A"/><path d="M11 3.2h2" stroke="#fff"/>',
};

/** The short name of a type ("System.Windows.Forms.Button" is "Button"; nested and generic types too). */
function shortName(typeName: string): string {
  const name = typeName.split(/[.+]/).pop() ?? typeName;
  return name.split("`")[0] ?? name;
}

/**
 * The icon key of a type: its own when the set has one, else by what its name says (a vendor's "FancyButton" is a
 * button, "OrderGrid" a grid), else a control or a component (<c>isControl</c> when known; an unknown type is a control).
 */
export function iconKey(typeName: string, isControl = true): string {
  const name = shortName(typeName);
  if (name in shapes) {
    return name;
  }

  const bySuffix: [RegExp, string][] = [
    [/Button$/, "Button"],
    [/Label$/, "Label"],
    [/(TextBox|Edit)$/, "TextBox"],
    [/ComboBox$/, "ComboBox"],
    [/ListBox$/, "ListBox"],
    [/(Grid|GridView)$/, "DataGridView"],
    [/Tree(View)?$/, "TreeView"],
    [/ListView$/, "ListView"],
    [/(Panel|Container)$/, "Panel"],
    [/Form$/, "Form"],
    [/(Picture|Image)(Box)?$/, "PictureBox"],
    [/(Menu|MenuStrip)$/, "MenuStrip"],
    [/(ToolBar|Strip)$/, "ToolStrip"],
    [/Timer$/, "Timer"],
    [/Dialog$/, "OpenFileDialog"],
  ];
  for (const [pattern, key] of bySuffix) {
    if (pattern.test(name)) {
      return key;
    }
  }

  return isControl ? "Control" : "Component";
}

/** The icon's SVG markup (16 x 16). */
export function iconMarkup(typeName: string, isControl = true): string {
  const body = shapes[iconKey(typeName, isControl)]!.replace(/"C"/g, '"currentColor"').replace(/"A"/g, '"var(--nt-accent)"');
  return `<svg class="icon" viewBox="0 0 16 16" width="16" height="16" aria-hidden="true">${body}</svg>`;
}

/** The icon as an element. */
export function iconElement(typeName: string, isControl = true): Element {
  const template = document.createElement("template");
  template.innerHTML = iconMarkup(typeName, isControl);
  const svg = template.content.firstElementChild!;
  svg.setAttribute("data-icon", iconKey(typeName, isControl));
  return svg;
}

/**
 * The toolbar's icons (16 x 16, currentColor only: a pressed button is drawn in the accent). Those of the designer's
 * toolbar are the WPF NT and MAUI NT designers' own (a 1.2 line with round ends), so the three toolbars look alike.
 */
const toolShapes: Record<string, string> = {
  theme: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><circle cx="8" cy="8" r="5.5"/><path d="M8 2.5a5.5 5.5 0 0 0 0 11z" fill="C"/></g>',
  toolbox: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><rect x="1.5" y="5.5" width="13" height="8" rx="1"/><path d="M5.5 5.5v-2h5v2M1.5 9h13M7 9v1.5h2V9"/></g>',
  properties: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M2 4h3M8 4h6M2 8h7M12 8h2M2 12h2M7 12h7"/><circle cx="6.5" cy="4" r="1.5"/><circle cx="10.5" cy="8" r="1.5"/><circle cx="5.5" cy="12" r="1.5"/></g>',
  outline: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 3h4M5 7h4M5 11h4M3 3v8h2M3 7h2"/><path d="M11 7h2.5M11 11h2.5M9.5 3h4"/></g>',
  grid: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M1.5 5.5h13M1.5 10.5h13M5.5 1.5v13M10.5 1.5v13" stroke-dasharray="1.5 1.5"/><rect x="5.5" y="5.5" width="5" height="5" fill="C"/></g>',
  taborder: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M2 4h9M8 1.5 11 4 8 6.5M14 1.5v5"/><circle cx="4" cy="11.5" r="2.5"/><path d="M3.3 10.6 4 10v3"/><rect x="9" y="9" width="5" height="5" rx="1"/></g>',
  visibility: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M1.5 8s2.5-4.5 6.5-4.5S14.5 8 14.5 8 12 12.5 8 12.5 1.5 8 1.5 8z"/><circle cx="8" cy="8" r="2"/></g>',
  code: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M5 4.5 1.5 8 5 11.5M11 4.5 14.5 8 11 11.5M9.5 2.5l-3 11"/></g>',
  undo: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M5 3 2 6l3 3"/><path d="M2 6h7.5a3.5 3.5 0 0 1 0 7H6"/></g>',
  redo: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><path d="M11 3l3 3-3 3"/><path d="M14 6H6.5a3.5 3.5 0 0 0 0 7H10"/></g>',
  zoomout: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><circle cx="7" cy="7" r="4.5"/><path d="M5 7h4M10.5 10.5l3.5 3.5"/></g>',
  zoomin: '<g fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"><circle cx="7" cy="7" r="4.5"/><path d="M5 7h4M7 5v4M10.5 10.5l3.5 3.5"/></g>',
  zoom: '<circle cx="6.5" cy="6.5" r="4.5" fill="none" stroke="C"/><path d="M10 10l4.5 4.5" stroke="C" stroke-width="1.6"/><path d="M4.5 6.5h4M6.5 4.5v4" stroke="C"/>',
  categorized: '<path d="M1.5 3h13M1.5 9h13" stroke="C" stroke-width="1.6"/><path d="M4 5.5h10M4 11.5h10M4 14h10" stroke="C"/>',
  alphabetical: '<path d="M1.5 7.5L4 1.5h1l2.5 6M2.6 5.5h3.8M1.5 9.5h6l-6 5h6" fill="none" stroke="C"/><path d="M12 2v11.5M9.5 11l2.5 3 2.5-3" fill="none" stroke="C"/>',
  events: '<path d="M9.5 1L3.5 9h4L6 15l6.5-8.5h-4z" fill="C"/>',
  pages: '<path d="M3.5 1.5h6l3 3v10h-9z" fill="none" stroke="C"/><path d="M9.5 1.5v3h3" fill="none" stroke="C"/><path d="M5.5 7.5h5M5.5 10h5M5.5 12.5h3" stroke="C" stroke-opacity="0.6"/>',
  showall: '<path d="M1.5 3.5h13M1.5 8h13M1.5 12.5h13" stroke="C" stroke-width="1.3"/><circle cx="4" cy="3.5" r="1.4" fill="C"/><circle cx="11" cy="8" r="1.4" fill="C"/><circle cx="6.5" cy="12.5" r="1.4" fill="C"/>',
  description: '<rect x="1.5" y="1.5" width="13" height="13" fill="none" stroke="C"/><path d="M1.5 10h13" stroke="C"/><path d="M3.5 12.2h6" stroke="C"/><path d="M3.5 4h9M3.5 6.5h9" stroke="C" stroke-opacity="0.5"/>',
  chevron: '<path d="M6 3.5L10.5 8 6 12.5" fill="none" stroke="C" stroke-width="1.2" stroke-linecap="round" stroke-linejoin="round"/>',
  moveup: '<path d="M8 13V3.5M3.5 7.5L8 3l4.5 4.5" fill="none" stroke="C" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>',
  movedown: '<path d="M8 3v9.5M3.5 8.5L8 13l4.5-4.5" fill="none" stroke="C" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>',
  promote: '<path d="M13 8H3.5M7.5 3.5L3 8l4.5 4.5" fill="none" stroke="C" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>',
  demote: '<path d="M3 8h9.5M8.5 3.5L13 8l-4.5 4.5" fill="none" stroke="C" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>',
  remove: '<path d="M3.5 3.5l9 9M12.5 3.5l-9 9" fill="none" stroke="C" stroke-width="1.3" stroke-linecap="round"/>',
  expandall: '<rect x="2.5" y="2.5" width="11" height="11" rx="1" fill="none" stroke="C"/><path d="M5 8h6M8 5v6" stroke="C" stroke-width="1.2"/>',
  collapseall: '<rect x="2.5" y="2.5" width="11" height="11" rx="1" fill="none" stroke="C"/><path d="M5 8h6" stroke="C" stroke-width="1.2"/>',
  search: '<circle cx="7" cy="7" r="4.2" fill="none" stroke="C" stroke-width="1.2"/><path d="M10.2 10.2l3.5 3.5" stroke="C" stroke-width="1.2" stroke-linecap="round"/>',
  dropdown: '<path d="M4 6l4 4 4-4" fill="none" stroke="C" stroke-width="1.3" stroke-linecap="round" stroke-linejoin="round"/>',
  ellipsis: '<circle cx="3.5" cy="8" r="1.1" fill="C"/><circle cx="8" cy="8" r="1.1" fill="C"/><circle cx="12.5" cy="8" r="1.1" fill="C"/>',
  iconsonly: '<rect x="1.5" y="1.5" width="5" height="5" fill="none" stroke="C"/><rect x="9.5" y="1.5" width="5" height="5" fill="none" stroke="C"/><rect x="1.5" y="9.5" width="5" height="5" fill="none" stroke="C"/><rect x="9.5" y="9.5" width="5" height="5" fill="none" stroke="C"/>',
  refresh: '<path d="M13 8a5 5 0 1 1-1.5-3.6" fill="none" stroke="C" stroke-width="1.4"/><path d="M12.5 1.5v3.5H9" fill="none" stroke="C" stroke-width="1.4"/>',
  localizable: '<circle cx="8" cy="8" r="6" fill="none" stroke="C"/><path d="M2 8h12M8 2c2 2 2 10 0 12M8 2c-2 2-2 10 0 12" fill="none" stroke="C"/>',
  bound: '<ellipse cx="8" cy="3.5" rx="5" ry="2" fill="none" stroke="C"/><path d="M3 3.5v9c0 1.1 2.2 2 5 2s5-.9 5-2v-9M3 8c0 1.1 2.2 2 5 2s5-.9 5-2" fill="none" stroke="C"/>',
  reset: '<path d="M3.5 8a4.5 4.5 0 1 0 1.3-3.2" fill="none" stroke="C" stroke-width="1.4"/><path d="M3.5 2v3.3h3.3" fill="none" stroke="C" stroke-width="1.4"/>',
  formtheme: '<rect x="1.5" y="2.5" width="13" height="11" fill="none" stroke="C"/><rect x="2" y="3" width="12" height="2.5" fill="C"/><circle cx="5.5" cy="9.5" r="1.5" fill="C"/><circle cx="10.5" cy="9.5" r="1.5" fill="none" stroke="C"/>',
};

/** The names of the toolbar's icons. */
export const toolIconNames: readonly string[] = Object.keys(toolShapes);

/** A toolbar icon's SVG markup, or an empty string for a name without one. */
export function toolIconMarkup(name: string): string {
  const body = toolShapes[name];
  return body === undefined ? "" : `<svg class="icon" viewBox="0 0 16 16" width="16" height="16" aria-hidden="true">${body.replace(/"C"/g, '"currentColor"')}</svg>`;
}

/** Fills each <c>[data-glyph]</c> element under <c>root</c> with its toolbar icon. */
export function fillToolIcons(root: ParentNode): void {
  for (const slot of root.querySelectorAll<HTMLElement>("[data-glyph]")) {
    slot.innerHTML = toolIconMarkup(slot.dataset["glyph"] ?? "");
  }
}
