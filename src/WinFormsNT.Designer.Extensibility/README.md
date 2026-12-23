[![WinForms-NT Designer: one designer, every IDE, every OS. Visual Studio, VS Code and Rider.](https://raw.githubusercontent.com/iceteagroup/WinForms-NT-Designer/main/docs/images/banner/banner-dark.svg)](https://winforms-nt.org/designer)

# IceTeaGroup.WinForms-NT.Designer.Extensibility

The extensibility API of the [WinForms-NT Designer](https://github.com/iceteagroup/WinForms-NT-Designer), the visual
form designer of [WinForms-NT](https://winforms-nt.org) for Visual Studio, VS Code and Rider. Reference it from a
control's **design assembly** to give the control designers, smart tags, property editors and input adorners
(namespace WinFormsNT.Design). The built-in designers use the same API.

![The WinForms-NT Designer in Visual Studio: the smart tag of a DataGridView, a designer action list written with this API](https://raw.githubusercontent.com/iceteagroup/WinForms-NT-Designer/main/docs/images/visual-studio-smart-tag.png)

The smart tag above (Choose Data Source, Edit Columns, the Enable options) is the DataGridView's built-in designer,
written with this API: your controls get the same.

## Quick start

Reference the package from the design assembly only:

```xml
<PackageReference Include="IceTeaGroup.WinForms-NT.Designer.Extensibility" Version="1.*-*" PrivateAssets="all" ExcludeAssets="runtime" />
```

1.\*-\* takes the newest 1.x package, previews included. The package is published under the IceTeaGroup.* prefix on
nuget.org (formerly WinForms-NT.Designer.Extensibility).

## Two assemblies

- The **runtime assembly** holds the controls and ships with applications. It does not reference this package.
- The **design assembly** (&lt;Runtime&gt;.Design.dll by convention) holds the designers. It references the runtime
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

Put the design assembly in the control package's design/ folder (next to lib/): NuGet does not reference or copy
it, so applications ship nothing of it, and the designer loads it from there. Folders per API level (design/2/)
let one package serve several designer versions; DesignerApi.Level is the level of the running designer. The package
carries an analyzer that checks a design assembly against the API level it targets (WinFormsNTDesignerApiLevel).

## More

- The guide: [docs/EXTENDING.md](https://github.com/iceteagroup/WinForms-NT-Designer/blob/main/docs/EXTENDING.md)
  (what a designer can do, adorners, editors, API levels, packing).
- A complete sample: [samples/ThirdPartyControl](https://github.com/iceteagroup/WinForms-NT-Designer/tree/main/samples/ThirdPartyControl).
- The WPF-NT and MAUI-NT designers have packages named alike: IceTeaGroup.WPF-NT.Designer.Extensibility and
  IceTeaGroup.MAUI-NT.Designer.Extensibility.

MIT license, Copyright (c) Ice Tea Group LLC.
