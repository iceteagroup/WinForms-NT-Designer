# Extending the designer

How a vendor makes its winforms-nt controls design well (Phase 6). Everything is .NET: one class per designer and
action list, against `WinFormsNT.Designer.Extensibility` (namespace `WinFormsNT.Design`). Nothing runs in the web
client or the IDE; the client shows what the designer describes as data.

Vendors get the API from the NuGet package `IceTeaGroup.WinForms-NT.Designer.Extensibility` (the three NT designers' packages are
named alike: `IceTeaGroup.WinForms-NT.Designer.Extensibility`, `IceTeaGroup.WPF-NT.Designer.Extensibility`, `IceTeaGroup.MAUI-NT.Designer.Extensibility`).
The `Publish` workflow (`.github/workflows/publish.yml`, run by hand, or by a pushed `v<version>` tag) packs it and pushes it to
nuget.org with trusted publishing. The WinForms API follows the WinForms designer model (`ComponentDesigner`, `ControlDesigner`, smart tags),
where the WPF and MAUI designers' APIs follow the XAML designer model (metadata, adorner and context menu providers,
property value editors).

## Two assemblies

- **The runtime assembly** holds the controls and is what applications ship. It does not reference the designer.
- **The design assembly** (`<Runtime>.Design.dll` by convention) holds the designers and action lists. It references
  the runtime assembly and `WinFormsNT.Designer.Extensibility` (the API comes from the designer at design time:
  reference it, do not copy it, `Private="false"`).

A control names its designer by type and assembly name, so the runtime assembly needs no reference to it:

```csharp
[Designer("Vendor.Gauges.Design.DialDesigner, Vendor.Gauges.Design")]
public class Dial : Control { ... }
```

## Where the designer finds design assemblies

1. **Next to the runtime assembly** (project references, or an application that copies the design assembly to its
   output; see `samples/ThirdPartyControl/App/App.csproj`).
2. **In the package's `design/` folder**, for a runtime assembly in `<package>/lib/<tfm>/`, the first of these that
   holds `Runtime.Design.dll`:
   1. `<package>/design/<level>/<tfm>/` and `<package>/design/<level>/`, where `<level>` is the highest API level not
      above the running designer's (`DesignerApi.Level`) that holds the assembly;
   2. `<package>/design/<tfm>/`;
   3. `<package>/design/`.

   NuGet does not reference or copy `design/`, so applications ship nothing of it.

A level folder is named by the integer of `DesignerApi.Level`, written plainly: `design/2/`, not `design/02/`,
`design/v2/` or an assembly version. A package with `design/2/`, `design/3/` and `design/9/` gives a designer of
level 3 the second and one of level 12 the third; a level whose folder does not hold the assembly asked for is passed
over for the next lower one. When no level folder is usable (every one is above the designer's, or there is none), the
folders without a level are used, and when there are none either the control gets the built-in designer. The
designer's log names the folder it took, with the levels it passed over as too new (a warning when it took none).

**Designers before level folders** (every designer of API level 1, and the first of level 2) read only
`design/<tfm>/` and `design/`: a folder `design/1/` is read by no designer of level 1. What those designers are to
load goes in the folders without a level ("Packing").

**The choice is made per design assembly**, by its name: a package with two design assemblies, one in `design/2/` and
`design/3/` and the other in `design/2/` only, gives a designer of level 3 the first from `design/3/` and the second
from `design/2/`. The folders of a package are therefore not a set that is taken whole. Design assemblies that
depend on each other must be in the same level folders, all of them.

The design assembly loads into the same load context as the project, so its types see the same winforms-nt and the same
controls; it is reloaded with the project after each build.

## What a designer can do

- `ControlDesigner.SelectionRules`: whether the control moves and from which edges it resizes (the client draws the
  handles and runs the drag).
- `ControlDesigner.SnapLines`: lines beyond the edges, such as the baseline of the control's text (the host adds the
  edges, margins and container padding).
- `ComponentDesigner.InitializeNewComponent`: the values a component gets when added from the toolbox.
- `ComponentDesigner.ActionLists`: the smart tag. A `DesignerActionList` returns header, text, property and method
  items; property items name properties of the list, method items its public methods. They change the component with
  `SetProperty` (through its property descriptor), and the designer writes the changes to the source as one undoable
  step.
- `[DesignerActionList]` on a property of the control: the property is in the smart tag, with the editor and the values
  the grid gives it, in a group per category. No design assembly is needed: the attribute is
  `System.Windows.Forms.Design.DesignerActionListAttribute` of WinForms-NT (from the preview after 1.0.0-preview.22). The
  designer finds it by its name, so a library that builds against an older version can declare its own. A property that
  is not browsable, or that one of the designer's lists already shows, is left out.
- `ParentControlDesigner` (containers): `DesignPadding`, `CanParent`. `DocumentDesigner` for roots.

- `ControlDesigner.Adorners`: things the designer paints over its control (a badge, a hint). Each `Adorner` gives its
  `Bounds` (relative to the control) and paints them in `Paint`; the designer paints them on a layer above the surface.
  They do not take input: a click on one selects the control. For regions that take input, see "Since API level 2".

## Since API level 2

`DesignerApi.Level` is the level of the API a design assembly runs against (a property, read at run time: the running
designer's level, not the one the assembly was compiled against): 1 is everything above, 2 adds what this section
lists. A design assembly built against level 2 does not load in an older designer (a missing member, reported
as WFD6001 like any other failure of a designer).

**The designer honors all of it.**

- **Input adorners**: `ControlDesigner.InputAdorners` returns regions over the control that take the pointer or the
  keyboard. An `InputAdorner` has an `Id` (stable within the designer, such as `column:1`) and `Bounds` (as
  `Adorner.Bounds`), both given to the constructor, and these properties, set in the object initializer: `Cursor`
  (`AdornerCursor`: `Default`, `Pointer`, `SizeHorizontal`, `SizeVertical`, `Move`, `Text`), `Look`, what the page
  draws for it (`AdornerLook`: `None`, `Line`, `Box`, `Button`, `Placeholder`), `Scope`, when it is offered
  (`AdornerScope`: `Selected`, the default, while the component is selected; `SelectedWithin`, while it or something
  inside it is; `Always`), `ToolTip`, and `Menu`, its right-click menu (a list of `AdornerMenuItem`: `DisplayName`
  and the callback `Invoked` in the constructor, `Enabled`, `Checked`, the sub-items `Items`, and
  `AdornerMenuItem.Separator`, for which `IsSeparator` is true). `InputAdorner.Component` names the component the
  adorner stands for when it is not the designer's own (a strip's designer declares the caption entry of each of its
  items): scope, activation and the menu then follow that component. The kinds are fixed, and a vendor writes no
  client code:
  - `DragAdorner(id, bounds, axis, dropped)`: dragged along its `Axis` (`DragAxis`: `Horizontal`, `Vertical` or
    `Both`) within `Minimum` and `Maximum` (null: no limit); the callback `Dropped` gets the distance dragged, a
    `Point`.
  - `ClickAdorner(id, bounds, clicked)`: clicked (`Clicked`); as a button it shows `Text` or its `Icon`
    (`AdornerIcon`: `None`, `Add`, `Expand`, `Collapse`, `DropDown`).
  - `TextAdorner(id, bounds, entered)`: text typed in place, with the `Text` it starts from, a `Placeholder` ("Type
    Here") and `Activation`, what opens it (`TextActivation`, flags: `Click`, the default, `ClickWhenSelected`,
    `Typing`; `None` opens it only as another entry's `EditNext`). The callback `Entered` gets a `TextEntry`: its
    `Text`, its `Key`, the key that ended it (`TextEntryKey`: `Enter`, `Tab`, `BackTab` for Shift+Tab, `Up`, `Down`,
    or `None` when the focus was lost) and `EditNext`, which
    the callback sets to the `Id` of the text adorner to open next, exactly as its designer gives it; when that
    adorner belongs to another component's designer, the callback also sets `EditNextComponent` to that component.
    The entry opens by a click (`Click`), by a click while the adorner's component is the only one selected
    (`ClickWhenSelected`; a press that moves still drags the control under it), or by a character typed while it is
    (`Typing`; the character starts the text). Enter, Tab, Shift+Tab, Up and Down end it and always call back, also
    with the text as it was (the key may open the next entry); losing the focus calls back with `TextEntryKey.None`
    when the text changed; Escape never calls back. A callback should not set a text that is as it was (nothing is
    then written). `EditNext` is honored when a text adorner of that id is offered once the callback ended: a
    callback selects the component whose selection its scope asks for.
- **Rules for the callbacks.** The callbacks (`Dropped`, `Clicked`, `Entered`, a menu item's `Invoked`) are given to the
  constructors and called by the designer only, never by a design assembly (they are hidden from completion). They run
  in the designer server, inside one recorded change: whatever a callback changes
  through property descriptors (`ComponentDesigner.SetProperty`), `IDesignerHost` and `IComponentChangeService` is
  written to the source as one undoable step. A callback that changes nothing (it opened a drop-down, expanded a node)
  writes nothing and adds no undo step. The page runs the gesture without a round trip and calls once when it ends. No
  input adorners are shown on a locked control, on an inherited component (declared by it or standing for it), while
  the tab order is shown, or where the control's containers have scrolled the adorner out of view.
  `ControlDesigner.GetHitTest` stays the tool for a click the control itself should get.
  An adorner that is always offered is not shown either where its control is covered: when its centre lies over
  its control and something else is in front there. A click adorner that draws nothing (`AdornerLook.None`: a
  region over the control) takes clicks only: a press on it that moves on is a press on the control under it,
  which is dragged as from anywhere else.
- **Three things the page does with adorners that lie together**. A `ClickAdorner` drawn as a button
  with `AdornerIcon.DropDown` that has a `Menu` is a list to choose from: a click opens the menu under it and
  `Clicked` is not called (give it one that does nothing); the choice runs the menu item's callback. A `TextAdorner`
  declared after a `DragAdorner` of the same place and the same component takes the click (its entry opens), and
  hands a press that moves to the drag adorner: a caption that is typed over something that is also dragged. A right
  click on a component that was not selected selects it first, and then shows the menu of the adorner under the
  pointer that stands for it, also when that adorner is only offered while the component is selected.
- **Enter, F2 and the double click where a text is typed in place**. While the one selected component has a
  text adorner that opens by typing, Enter and F2 open that entry instead of the default action. A double click
  over a text adorner that opens only by a click on the selected component (`ClickWhenSelected` without `Click`: a
  caption over the component itself) is the component's default action, not a click for the text; over one a click
  always opens ("Type Here") it is for the text.
- **Localizable forms**. What a callback changes of a component whose values a Localizable form keeps in
  its .resx goes to the .resx when the property is localizable, and a component a callback creates there is
  written with `resources.ApplyResources` and its localizable values in the .resx: a designer does nothing for it.
- **A strip's items.** A designer that adds, removes or reorders the items of a `ToolStrip` or of a menu item
  (`Items`, `DropDownItems`) tells `IComponentChangeService` that the collection property changed
  (`OnComponentChanging`, `OnComponentChanged` with the property's descriptor): the collection is written again in
  its new order, in the callback's one undo step. The built-in strip designer does all its editing this way.
- **Keep `InputAdorners` cheap.** The designer asks every visible control's designer after every change of the design
  or the selection, and filters by `Scope` afterwards. A designer whose adorners all need a selection should return
  none early when nothing of its own is selected (`ISelectionService`, below) and build nothing costly in the getter.
  A list with two adorners of one id, a null menu or an adorner standing for a component outside the design counts
  as the designer's failure.
- **Drop slots**: `ControlDesigner.GetDropSlots(dragged)` returns the places the control offers a dragged component, as
  `DropSlot` values (`Area`: where the pointer selects the slot; `Mark`: what is drawn there, a bar when it is at most
  4 units thin, else a box; `Tag`: the designer's own data), relative to the control's top-left corner. It is asked
  once when a drag begins, for one component dragged alone (a new instance for a toolbox item). Areas may overlap:
  the first slot of the list whose area holds the pointer is the one. A control dropped into a container is placed by
  the designer's host, and the slot's `Tag` may say where, for the two layout panels only: on a
  `FlowLayoutPanel` an `int` is the index among its designed controls, counted without the dragged one (the order of
  their `Controls.Add` statements); on a `TableLayoutPanel` a `TableLayoutPanelCellPosition` is the cell. On any
  other container, and with any other tag or none, the slot only draws its mark and the control is placed by where
  it was dropped (an index for other containers waits for a tag type of its own). A container that offers slots
  takes a drop in one of them only: released where none is, nothing is dropped. At most 1000 slots are used.
  `ControlDesigner.OnDrop(dragged, slot)` places a component the host does not place: when one component
  that is not a control (a strip's item) is dragged, the control it belongs to is asked `GetDropSlots` for it, and a
  drop in one of those slots calls that control's designer's `OnDrop` with the slot, inside one recorded change (one
  undo step). Released where no slot is, nothing happens. The built-in strip designer moves its items so.
- **Property helpers**: `ComponentDesigner.GetProperty(name)`, `SetProperty(name, value)` and
  `SetProperty(component, name, value)` read and write through the property descriptor, as an action list's do.
- **New components**: in `InitializeNewComponent`, `NewComponentValues.AddChild(type, collection)` adds a child
  component created with the new one and returns the child's values, whose `Name` is the name the designer gave it;
  `collection` names the collection property of the new component the child goes into (`TabPages` for a tab control's
  first pages, `Items`, `Columns`) and is `Controls` when left out. The host reads them as `NewComponentChild` values. `NewComponentValues.AddItem(collection, item)` adds an item to a collection the property cannot replace (a
  table's `ColumnStyles`). Both are written in the add's one undoable step. What the designer writes for them:
  - a child is a component of the form like any other (a field, `this.dial1 = new Dial();`, a section with the values
    set on the `NewComponentValues` that `AddChild` returned), named by the designer (`dial1`, the first free number);
    it can have children and items of its own;
  - a child control in `Controls` (or a tab page in `TabPages`) is added with `this.deck1.Controls.Add(this.dial1);`,
    in the order of the `AddChild` calls, and gets `Name`, its default `Size` and a `TabIndex` unless the values set
    them; set `Location` to place it;
  - a child in another collection is added with `this.x.Collection.Add(this.child);`;
  - an item is written as `this.ruler1.Marks.Add(50);`, the value as a property value is written.

  ```csharp
  public override void InitializeNewComponent(NewComponentValues values)
  {
      NewComponentValues dial = values.AddChild(typeof(Dial));   // a Dial in the new deck's Controls
      dial.Set(nameof(Dial.Value), 50);
      // In the ruler's designer: values.AddItem(nameof(Ruler.Marks), 100); writes this.ruler1.Marks.Add(100);
  }
  ```

  The type must be a component with a public constructor without parameters (or one taking an `IContainer`), the
  collection a property of the new component, and a child without a collection a control. A request that cannot be
  written counts as the designer's failure, like an exception ("When a designer fails"): the component is added
  with the built-in designer's values and nothing of the failed attempt is written. The designer of a component that
  is not a control (a vendor's timer) is asked in the same way.
- **A control that docks by itself**: a control whose type carries `System.Windows.Forms.DockingAttribute` with
  `DockingBehavior.AutoDock`, added to an empty container (not the form, not a layout panel), fills it (`Dock = Fill`,
  no `Location` or `Size`). The designer reads the attribute; a designer has nothing to do.
- **Snaplines**: `SnapLine.Priority` (`SnapLinePriority`: Low, Medium by default, High). A dragged edge takes the
  nearest line within reach; among lines as near as it (no more than a design unit farther) the highest priority
  wins, so a priority never makes another line unreachable. The host's own lines: edges Medium; margins, padding
  and the form's snap lines High; the built-in designers give their text baselines High. A control placed by a flow
  or table layout panel is given no lines to snap to.
- **Smart tags**: the smart tag opens by itself when the component is added from the toolbox (not when it is pasted).
  `DesignerActionList.AutoShow` is true by default: override it with false in a list that does not ask for it. The
  smart tag opens when any of the component's lists that has items asks for it.
- **The selection** (a service, not a type of this API): the designer offers
  `System.ComponentModel.Design.ISelectionService` through `GetService`, so a designer can follow the selection
  (`SelectionChanged`, raised before the selection's glyphs and adorners are built) and select what it creates
  (`SetSelectedComponents`, inside a callback: the page shows the new selection when the callback ends).
- **Windows over the form**: a popup window a designed control shows while designing (a drop-down its
  designer opens for the selection and keeps open by cancelling its `Closing`) is shown over the form at its place and follows the
  zoom. It takes no input: a press on it is a press on the design. The designer shows and closes it in answer to
  `ISelectionService.SelectionChanged`; what is open is view state and is not written.
- **Where each is built and shown.** Drag and click adorners, their menus and the rules for the callbacks; text adorners and their entries; windows over the form; drop slots for controls; `AddChild`, `AddItem` and `AutoShow`; `SnapLine.Priority`; the property helpers and the
  selection service. `samples/ThirdPartyControl/Vendor.Gauges.Design` shows them:
  - `DialDesigner`: a drag adorner on both axes, a button with a menu, a snap line of Low priority;
  - `DeckDesigner`: a button offered while anything inside the control is selected, one adorner standing for each
    child (`Component`), and a child added with a new component;
  - `RackDesigner`: a child that has a child of its own; `LegendDesigner`: a child in a collection other than
    `Controls`; `RulerDesigner`: items added with `AddItem`; `StubDesigner`: a request that cannot be written;
  - `MarkerDesigner`: a caption typed in place and a "Type Here" entry that adds a control.

  The sample has no drop slots; the built-in designers do
  (`src/WinFormsNT.Designer.Designers`, written on this API only): the flow and table layout panels offer slots,
  the split container, the list view and the
  tree view declare adorners that are always offered (the splitter, the columns' edges in the header, the nodes'
  expand buttons), the table its lines and track menus, the strips their "Type Here" entries.

### A worked example: the sample's dial and marker

`DialDesigner` (`samples/ThirdPartyControl/Vendor.Gauges.Design/DialDesigner.cs`) gives a selected dial a handle on
its rim that is dragged to set the value, and a button under it with a menu:

```csharp
public override IReadOnlyList<InputAdorner> InputAdorners
{
    get
    {
        int value = ((Dial)Control).Value;
        Point handle = RimPoint(value);
        return
        [
            // Dropped, the point the handle was dragged to gives the value.
            new DragAdorner("rim", new Rectangle(handle.X - 5, handle.Y - 5, 10, 10), DragAxis.Both,
                delta => SetValue(ValueAt(new Point(handle.X + delta.X, handle.Y + delta.Y))))
            {
                Look = AdornerLook.Box,
                Cursor = AdornerCursor.Move,
                ToolTip = "Drag around the dial to set its value",
                Minimum = -Control.Width,
                Maximum = Control.Width,
            },
            new ClickAdorner("half", new Rectangle(0, Control.Height + 4, 40, 18), () => SetValue(50))
            {
                Look = AdornerLook.Button,
                Cursor = AdornerCursor.Pointer,
                Text = "50",
                Menu =
                [
                    new AdornerMenuItem("Empty", () => SetValue(0)) { Enabled = value != 0 },
                    new AdornerMenuItem("Full", () => SetValue(100)) { Checked = value == 100 },
                ],
            },
        ];
    }
}

// Through the property descriptor, so the designer writes this.dial1.Value = ...; as one undo step.
private void SetValue(int value)
{
    if (value != ((Dial)Control).Value)
    {
        SetProperty(nameof(Dial.Value), value);
    }
}
```

Neither adorner sets `Scope`: both are offered while the dial is selected. The bounds are relative to the dial's
top-left corner and may lie outside it (the button is under the dial). The page runs the drag and calls `Dropped`
once, with the distance; a drop that gives the same value changes nothing and adds no undo step.

`MarkerDesigner` types a marker's text over it, and adds markers from a "Type Here" entry beside it:

```csharp
public override IReadOnlyList<InputAdorner> InputAdorners =>
[
    new TextAdorner("caption", new Rectangle(0, 0, Control.Width, Control.Height), EnterCaption)
    {
        Text = Control.Text,
        Activation = TextActivation.ClickWhenSelected | TextActivation.Typing,
    },
    new TextAdorner("new", new Rectangle(Control.Width + 6, 0, 70, Control.Height), EnterNew)
    {
        Placeholder = "Type Here",
        Look = AdornerLook.Placeholder,
        Cursor = AdornerCursor.Text,
    },
];

private void EnterNew(TextEntry entry)
{
    if (entry.Text.Trim().Length == 0 || Control.Parent == null)
    {
        return;
    }

    // A component the callback creates through IDesignerHost is written with the callback's one undo step.
    Marker marker = (Marker)Host.CreateComponent(typeof(Marker));
    marker.Location = new Point(Control.Left, Markers.Max(m => m.Bottom) + 6);
    marker.Text = entry.Text;
    Control.Parent.Controls.Add(marker);

    if (entry.Key == TextEntryKey.Enter)
    {
        // Enter goes on with the new marker's own "Type Here": select it (its entries are offered while it is
        // selected), then name the entry and the component it belongs to.
        Selection.SetSelectedComponents(new object[] { marker });
        entry.EditNext = "new";
        entry.EditNextComponent = marker;
    }
}
```

(Shortened: the sample also goes on with Tab, and `EnterCaption` sets `Text` and moves to the neighbour's caption on
Tab, Shift+Tab, Up and Down. `Host` and `Selection` are `GetService(typeof(IDesignerHost))` and
`GetService(typeof(ISelectionService))`.) The form that shows them is
`samples/ThirdPartyControl/App/MarkersForm.cs`; `DeckForm` and `GaugesForm` show the deck and the dial.

## Since API level 3

`DesignerApi.Level` is 3 in a designer that has this section. A design assembly that uses it targets level 3
(`WinFormsNTDesignerApiLevel`, `design/3/`).

- **`IToolboxUser`**: a root designer (a `DocumentDesigner`'s subclass named by the root's `[Designer(...,
  typeof(IRootDesigner))]`) that implements it decides in code which toolbox items its design takes, as Visual
  Studio's `System.Drawing.Design.IToolboxUser`. `GetToolSupported(Type toolType)` is asked for an item when a
  `[ToolboxItemFilter]` of type `Custom` says so (see "Toolbox"); false leaves the item
  out of the toolbox, and adding it is refused.

## Since API level 4

`DesignerApi.Level` is 4 in a designer that has this section. A design assembly that uses it targets level 4
(`WinFormsNTDesignerApiLevel`, `design/4/`).

- **`DesignerActionService`**: `GetService(typeof(DesignerActionService))` gives a component's smart-tag lists
  (`GetComponentActions`: its designer's `ActionLists`, then the lists added) and lets a designer add lists to any
  component of the design (`Add`, `Remove`, `Contains`), as Visual Studio's service of that name. Lists added belong
  to the load they were added in: add them again when the designer is initialized.
- **`DesignerActionUIService`**: `ShowUI`, `HideUI` and `Refresh`, as Visual Studio's service. The page lists a smart
  tag again after every change made from it, so `Refresh` has nothing to do, and whether the panel is open is the
  page's own state: `ShowUI` and `HideUI` are accepted and change nothing. A new component's smart tag opens by itself
  unless its lists refuse (`AutoShow`).

## Design-time services

A designer reaches the standard `System.ComponentModel.Design` services with `GetService` (its component's site). The
designer implements them itself, for the design shown now. Keep in mind that the design is loaded again from the
source after every change: each load has new components, designers and services, so a designer subscribes in
`Initialize` and lets go in `Dispose`.

| Service | What it does here |
|---|---|
| `IComponentChangeService` | `ComponentChanging` and `ComponentChanged` for every property change made to the live design (the property grid, a smart tag, an adorner's callback, a drag), `ComponentAdding`/`ComponentAdded` and `ComponentRemoving`/`ComponentRemoved` for components the designer host creates and destroys and for the Delete command, `ComponentRename` for a rename. What a handler changes inside a callback is written with the callback's change. Components added from the toolbox, pasted or copied by a Ctrl drag are created by the load that follows the edit: once their designers exist (after `InitializeNewComponent`), `ComponentAdding` and `ComponentAdded` are raised for each on that design, and what a handler changes is written in the same undo step as the drop or paste. |
| `IDesignerHost` | `CreateComponent` and `DestroyComponent` (inside a callback), transactions, `GetDesigner`, `GetType`. `Loading` is true until every designer of the load exists; then `LoadComplete` and `Activated` are raised once. `Deactivated` is raised when the design is replaced by the next load or closed. |
| `ISelectionService` | The selection, `SelectionChanged`, and `SetSelectedComponents` inside a callback. |
| `INameCreationService` | The names the toolbox gives (`dial1`, `dial2`...), and whether a name is a valid, unused field name. |
| `IReferenceService` | The design's components by name and type, and the component an object belongs to (a part such as `splitContainer1.Panel1` belongs to its control). |
| `IExtenderProviderService`, `IExtenderListService` | A provider a designer adds extends the designed components for `TypeDescriptor` (design-time state its own code reads and sets). The property grid lists and writes the properties of providers that are components of the form (a `ToolTip`), which the code can call. |
| `IEventBindingService` | A component's events as properties whose value is the handler's name. Set inside a callback, the `+=` statement is written with the callback's change, and an empty handler is added to the code file when it has none of that name. `ShowCode` answers false: the IDE shows a handler the user wires from the Events tab. |
| `IMenuCommandService` | `AddCommand`, `RemoveCommand`, `FindCommand`, `AddVerb`, `RemoveVerb`; `Verbs` holds the verbs added and those of the primary selection's designer. `GlobalInvoke` runs a command a designer added; for a standard command it runs the designer's own (`StandardCommands.Delete`, `Copy`, `Cut`, `Paste`, `Undo`, `Redo`, `SelectAll`, the align, size, spacing and center commands, `BringToFront`, `SendToBack`, `SizeToGrid`, `AlignToGrid`, `LockControls`, `TabOrder`, `SnapToGrid`) once the callback's change has been written, as a change of its own. The page has no menu of designer commands and verbs, and `ShowContextMenu` shows nothing. |
| `IDesignerSerializationService` | `Serialize` copies components as the Copy command does (the code that creates them). `Deserialize` puts that copy on the designer's clipboard and pastes it once the callback's change has been written, as Paste does (a change of its own; the components pasted are named anew), and returns no objects: the components are created by the paste. |
| `DesignerActionService`, `DesignerActionUIService` | See "Since API level 4". |
| `System.Windows.Forms.Design.IUIService` | See "When a designer fails". |

A handler of these services' events that throws is not called again; when it is a designer's method, it is that
designer's failure (WFD6001).

## Property editors

A property names its editor with a string, so the runtime assembly does not reference the designer:

```csharp
[Editor("Vendor.Gauges.Design.AccentEditor, Vendor.Gauges.Design", "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility")]
public Color Accent { get; set; }
```

The editor derives from `PropertyEditor` and returns a winforms-nt control from `CreateEditor`. The designer streams the
control in a popup, the only surface that takes the user's mouse and keyboard; it calls `context.Commit(value)` to write
the value (one undoable step) or `context.Cancel()`. Escape and a click elsewhere cancel. See
`samples/ThirdPartyControl/Vendor.Gauges.Design/AccentEditor.cs`. Smart-tag property items show a "…" button for
properties with an editor; the property grid (Phase 7) does too.

A property that names no such editor gets the one the designer's editor catalog resolves: one of the
designer's own (images, data sources, an image list's images, an image of the related image list...), the
`UITypeEditor` its `[Editor]` names when winforms-nt has a type of that simple name, or the one of its type (colors,
fonts, dates, collections). A type with none of these still gets an editor in four cases, so a control's
own types need no design assembly for them:

| The property | Its editor | What is written |
|---|---|---|
| A list (not an array) of plain objects with a public parameterless constructor, whether it can be set or not (not a list the control leaves null) | The collection editor | Each item as a local of `InitializeComponent`, see below. Mark a read-only list `[DesignerSerializationVisibility(Content)]`. |
| An array of numbers, strings, dates or enumeration values (not of bytes or characters) | A drop-down, a value per line (Ctrl+Enter accepts), as the type's converter writes and reads it | `this.sampler1.Ticks = new int[] {10, 20, 35};` |
| An `object` whose converter reads no text | The same drop-down | The string typed: `this.sampler1.Payload = "first";` |
| A `Nullable<T>` whose `T` has an editor | That editor under a "(none)" row | The value; "(none)" as any value set in the grid (no statement when that is the default, else `= null`) |

A list of plain objects, as `samples/CustomControls` writes one (`Sampler.Markers`, a `List<Marker>`):

```csharp
CustomControls.Marker marker1 = new CustomControls.Marker();
CustomControls.Marker marker2 = new CustomControls.Marker();
...
marker1.Label = "Start";
marker1.Position = 30;
this.sampler1.Markers.AddRange(new CustomControls.Marker[] {
            marker1,
            marker2});
```

`AddRange` when the list has one that takes an array, else an `Add` each. The locals belong to the control: they
are removed with it and copied with it (under new names). A property of an item whose value no code can be written
for (an image, an object without a converter) is reported as a problem of the document when the list is written.
On an inherited control such a list has no editor (it is filled in the base class).

## Packing

Put the runtime assembly in `lib/<tfm>/` and the design assembly in `design/`, so applications do not reference it.
Which folder of `design/` depends on the designers it is for:

- `design/<tfm>/` is read by every designer, also by those before level folders, which read nothing else. Put there
  the build for the oldest designer you support (written against API level 1 if that is a designer of level 1).
- `design/<level>/<tfm>/` is read by designers of that level and above, in place of `design/<tfm>/`. Put there a
  build that uses the API up to that level.

A vendor that supports old and new designers builds the design assembly twice and packs both: the build without
anything of "Since API level 2" in `design/net10.0/`, the build with it in `design/2/net10.0/`. Build each with its
`WinFormsNTDesignerApiLevel` (1 and 2), and the analyzer reports what a level does not have (WFDA005, "The
analyzer"). A design assembly that uses a later level and is packed in `design/<tfm>/` only is loaded by older
designers too, which report its missing members as a failing designer (WFD6001) and use the built-in one.

`samples/ThirdPartyControl/Vendor.Gauges/Vendor.Gauges.csproj` has one build, of level 2, and packs it in both
folders, so that the designers before level folders find it as they did:

```xml
<None Include="../Vendor.Gauges.Design/bin/$(Configuration)/net10.0/Vendor.Gauges.Design.dll" Pack="true" PackagePath="design/2/net10.0/;design/net10.0/" />
```

The design assembly may contain only .NET code: no native libraries or P/Invoke (the designer runs on every operating
system; WFDA002).

## The analyzer

The `IceTeaGroup.WinForms-NT.Designer.Extensibility` package brings an analyzer that checks a design assembly while it is built
(it looks only at projects that reference the API). Its rules are warnings:

| Rule | Reported when |
| --- | --- |
| WFDA001 | The design assembly references one of the stock desktop or design-time assemblies (`System.Design`, `System.Windows.Forms.Design`, `PresentationFramework`, the stock `System.Windows.Forms`, ...): the designer runs on winforms-nt and has none of them. Usually `UseWindowsForms` or `UseWPF` is set. |
| WFDA002 | A method or local function is declared `extern` or with `DllImport` or `LibraryImport`. Other ways to native code (function pointers, `NativeLibrary`, native files in the package) are not looked for: see "Packing". |
| WFDA003 | A `[Designer]` or `[Editor]` attribute names a type of this design assembly that does not exist, or that does not derive from the API's base: `ComponentDesigner` (`ControlDesigner` when the attribute is on a control) or `PropertyEditor`. The designer would use its built-in designer or editor without a word. |
| WFDA004 | A `[Designer]` or `[Editor]` attribute names a type the designer cannot create: it is abstract, it has no public constructor without parameters, or it is generic and the name gives no type arguments. Types that no attribute names are not looked at (an abstract base class, a designer your own code creates). |
| WFDA005 | The assembly uses a type or member of an API level above the one it targets. |
| WFDA006 | `WinFormsNTDesignerApiLevel` is set and is no level: an integer from 1 in plain digits, as a level folder is named (`2`, not `02` or `2.0`). WFDA005 then reports nothing. |

WFDA003 and WFDA004 read the attributes where they are: on the controls of the runtime assembly the design assembly
references, and on anything in the design assembly itself. A name without an assembly is looked up in the assembly of
the control, as the designer does. A nested type is named `Outer+Inner`. An `[Editor]` attribute counts when its base
type is `WinFormsNT.Design.PropertyEditor`. **Only names whose assembly part is this design assembly's name are
checked**: a typing error in the assembly's name (`Vendor.Gauges.Desing`) is not seen, since the name then points at
an assembly the analyzer does not know, and the designer finds no design assembly. WFDA001, WFDA003, WFDA004 and
WFDA006 are about the whole assembly and appear when it is built, not while typing.

**Suppressing.** WFDA001, WFDA006 and a WFDA003 or WFDA004 about an attribute of the runtime assembly have no place in
the design assembly's source, so `#pragma warning disable` and `[SuppressMessage]` do not reach them: suppress them for
the project, with `<NoWarn>$(NoWarn);WFDA003</NoWarn>` or `dotnet_diagnostic.WFDA003.severity = none` in a
`.globalconfig` or `.editorconfig`. The others are suppressed where they are reported, as any warning.

For WFDA005, say which level the design assembly targets: the lowest level of the designers that load it, which is
the level of the folder it is packed in, or 1 for a build in `design/<tfm>/` that designers of level 1 are to load:

```xml
<PropertyGroup>
  <WinFormsNTDesignerApiLevel>1</WinFormsNTDesignerApiLevel>
</PropertyGroup>
```

A designer of level 1 does not have `InputAdorners`, `SetProperty` or `DesignerApi.Level`: a use of one fails in it,
and the analyzer reports each such use, also an override of such a member and a use through a class of your own that
overrides it. A type named through a `using` alias is reported at the alias's directive. Without the property nothing
is reported: the assembly targets the level of the API it references. `samples/ThirdPartyControl/Vendor.Gauges.Design`
says 2. A project that references the API assembly by path instead of the package (as that sample does) names the
analyzer and the property itself: `<Analyzer Include="...WinFormsNT.Designer.Extensibility.Analyzers.dll" />` and
`<CompilerVisibleProperty Include="WinFormsNTDesignerApiLevel" />`.

## When a designer fails

Every call into a design assembly is guarded: if it throws, the component gets its default designer, the document
reports a warning (WFD6001) with the exception and its stack trace, and the session goes on. A designer's callback
(a smart-tag method, an input adorner's) finds `System.Windows.Forms.Design.IUIService` through `GetService`:
`ShowMessage` and `ShowError` are reported as problems of the document (WFD6002) when the callback has ended;
`ShowDialog`, `GetDialogOwnerWindow` and a message with a choice throw `NotSupportedException` (nothing can be shown
or asked from inside a callback). Editors are not given the service. A designer type that fails
three times is not used again until the project is rebuilt.

## Toolbox

Nothing in the toolbox is listed by name: it reflects over winforms-nt's assemblies (those of the package the project
restores), then the project's own, its packages' (also those its code does not use yet) and its project references'.

- **What is offered**: public, creatable components (a parameterless constructor or one taking an `IContainer`) that do
  not hide themselves. The nearest `[ToolboxItem]` up the base chain decides: `[ToolboxItem(false)]` (a
  `ToolboxItemAttribute` without a type) hides a type and the types derived from it in the same assembly until one says
  `[ToolboxItem(true)]`. A `false` declared in another assembly does not hide: winforms-nt marks `Control`,
  `ScrollableControl` and `ContainerControl` false and each of its controls true, and your control derived from them is
  an item without saying so. `[DesignTimeVisible(false)]`, `[Browsable(false)]`, `[EditorBrowsable(Never)]` and
  `[Obsolete]` hide too. Forms, and a type declaring a root designer itself (`UserControl`), are documents rather than
  items, unless the type declares `[ToolboxItem]` itself. The WPF NT and MAUI NT designers read these the same way.
- **Categories**: a type's `[Category]` ("Modern" for winforms-nt's Modern controls). Else winforms-nt's types go by
  kind (Common Controls, Containers, Menus & Toolbars, Data, Components, Printing, Dialogs) and the others in their
  assembly's own ("Vendor.Gauges Components").
- **Filters**: `[ToolboxItemFilter]` as Visual Studio applies it, where the selection is. The designer's filters are those
  of the selected container (else the selection's nearest container, else the root component) and of its designer; the
  item's those of its type (both inherited, as `TypeDescriptor` reads them). An item is
  offered unless a `Require` filter of either side has no filter of the same string on the other, or a filter string
  both share is of type `Prevent` on either side. When the designer has a `Custom` filter, or the item a `Custom` filter
  whose string the designer shares, that
  designer decides if it implements `IToolboxUser` (since API level 3). `Allow` filters change nothing. An item the
  container does not take is greyed in the toolbox, and adding it there is refused. A filter is inherited and a root's
  filters are its designer's: put `Require` only on types that are never the root of a document.
- **Icons**: a vendor's `[ToolboxBitmap]` or embedded `Type.png`/`Type.bmp` image; winforms-nt's controls, the Modern
  ones included, are drawn by the page.
