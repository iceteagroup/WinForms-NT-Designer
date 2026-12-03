// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>What a component's Property Pages changed: each property's code, or null where it went back to its default.</summary>
internal sealed record PropertyPagesChange(IReadOnlyList<(string Property, string? Code)> Changes);

/// <summary>
///  Property Pages, as Visual Studio's grid has the button: the component's own editor of its properties (its
///  ComponentEditor; a WindowsFormsComponentEditor shows its pages in a dialog). It changes the live component; what it
///  changed is compared with the properties written before, and written as the grid writes them, in one undo step.
/// </summary>
internal sealed class PropertyPagesEditor(ComponentEditor editor) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (context?.Instance is not { } component)
        {
            return null;
        }

        Dictionary<string, string> before = DocumentHost.SerializedProperties(component).ToDictionary(p => p.Property, p => p.Code, StringComparer.Ordinal);
        bool changed = editor is WindowsFormsComponentEditor pages ? pages.EditComponent(context, component, owner: null) : editor.EditComponent(context, component);
        if (!changed)
        {
            return null;
        }

        Dictionary<string, string> after = DocumentHost.SerializedProperties(component).ToDictionary(p => p.Property, p => p.Code, StringComparer.Ordinal);
        List<(string, string?)> changes =
        [
            .. after.Where(p => !before.TryGetValue(p.Key, out string? code) || code != p.Value).Select(p => (p.Key, (string?)p.Value)),
            .. before.Keys.Where(p => !after.ContainsKey(p)).Select(p => (p, (string?)null)),
        ];
        return changes.Count == 0 ? null : new PropertyPagesChange(changes);
    }
}
