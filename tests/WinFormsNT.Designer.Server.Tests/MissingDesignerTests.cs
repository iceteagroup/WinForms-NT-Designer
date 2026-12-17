// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A component whose Designer attribute names a designer that is not there (its design assembly is missing) gets the
///  built-in designer, and that is said (the document's problems, WFD6003, and the log); a stock designer's name
///  (System.Design) is not.
/// </summary>
public sealed class MissingDesignerTests
{
    [Designer("Nowhere.Design.GaugeDesigner, Nowhere.Design")]
    private sealed class Gauge : Component
    {
    }

    [Designer("System.ComponentModel.Design.ComponentDesigner, System.Design")]
    private sealed class Plain : Component
    {
    }

    [Fact]
    public async Task ADesignerNotFound_IsSaid_AndTheBuiltInOneStandsIn()
    {
        List<(IComponent Component, string Designer)> said = [];
        void OnNotFound(IComponent component, string designer) => said.Add((component, designer));
        ComponentDesigners.DesignerNotFound += OnNotFound;
        try
        {
            await Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                using Gauge gauge = new();
                using Plain plain = new();
                Assert.NotNull(ComponentDesigners.Of(gauge, isRoot: false));
                Assert.NotNull(ComponentDesigners.Of(plain, isRoot: false));
                Assert.Contains(said, s => s.Component == gauge && s.Designer == "Nowhere.Design.GaugeDesigner, Nowhere.Design");
                Assert.DoesNotContain(said, s => s.Component == plain);
            });
        }
        finally
        {
            ComponentDesigners.DesignerNotFound -= OnNotFound;
        }
    }
}
