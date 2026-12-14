# WinForms-NT.Designer.Extensibility

The extensibility API of the [WinForms-NT Designer](https://github.com/iceteagroup/WinForms-NT-Designer), the visual
form designer of [WinForms-NT](https://winforms-nt.org) for Visual Studio, VS Code and Rider. Reference it from a
control's **design assembly** to give the control designers, smart tags, property editors and input adorners
(namespace `WinFormsNT.Design`). The built-in designers use the same API.

## Two assemblies

- The **runtime assembly** holds the controls and ships with applications. It does not reference this package.
- The **design assembly** (`<Runtime>.Design.dll` by convention) holds the designers. It references the runtime
  assembly and this package; the designer supplies the API at design time, so nothing of it is copied or shipped.

The control names its designer by type and assembly name:

```csharp
// Vendor.Gauges.dll
[Designer("Vendor.Gauges.Design.DialDesigner, Vendor.Gauges.Design")]
public class Dial : Control { ... }
```

```csharp
// Vendor.Gauges.Design.dll
using WinFormsNT.Design;

public class DialDesigner : ControlDesigner
{
    // The smart tag
    public override IReadOnlyList<DesignerActionList> ActionLists => [new DialActions((Dial)Control)];

    // A dial dropped from the toolbox starts half full
    public override void InitializeNewComponent(NewComponentValues values) => values.Set(nameof(Dial.Value), 50);
}

public class DialActions(Dial dial) : DesignerActionList(dial)
{
    public int Value
    {
        get => (int)GetProperty(nameof(Dial.Value))!;
        set => SetProperty(nameof(Dial.Value), value);
    }

    public void Reset() => SetProperty(nameof(Dial.Value), 0);

    public override IReadOnlyList<DesignerActionItem> GetItems() =>
    [
        new DesignerActionHeaderItem("Dial"),
        new DesignerActionPropertyItem(nameof(Value), "Value"),
        new DesignerActionMethodItem(nameof(Reset), "Reset to zero"),
    ];
}
```

## Shipping the design assembly

Put the design assembly in the control package's `design/` folder (next to `lib/`): NuGet does not reference or copy
it, so applications ship nothing of it, and the designer loads it from there. Folders per API level (`design/2/`)
let one package serve several designer versions; `DesignerApi.Level` is the level of the running designer. The package
carries an analyzer that checks a design assembly against the API level it targets (`WinFormsNTDesignerApiLevel`).

## More

- The guide: [docs/EXTENDING.md](https://github.com/iceteagroup/WinForms-NT-Designer/blob/main/docs/EXTENDING.md)
  (what a designer can do, adorners, editors, API levels, packing).
- A complete sample: [samples/ThirdPartyControl](https://github.com/iceteagroup/WinForms-NT-Designer/tree/main/samples/ThirdPartyControl).
- The WPF-NT and MAUI-NT designers have packages named alike: `WPF-NT.Designer.Extensibility` and
  `MAUI-NT.Designer.Extensibility`.

MIT license, Copyright (c) Ice Tea Group LLC.
