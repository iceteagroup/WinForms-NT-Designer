// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The grid's (DataBindings) of a control.</summary>
public sealed partial class DocumentHost
{
    /// <summary>The path prefix of a binding's row: <c>DataBindings.Text</c> is the binding of Text.</summary>
    internal const string BindingPrefix = "DataBindings.";

    /// <summary>The (DataBindings) row of the Advanced dialog.</summary>
    internal const string AdvancedRow = "(Advanced)";

    /// <summary>
    ///  The properties a control's (DataBindings) lists, as Visual Studio does: Tag and Text, the properties marked
    ///  <c>[Bindable(true)]</c>, the one of <c>[DefaultBindingProperty]</c>, and any bound in the code; by name.
    /// </summary>
    internal static IReadOnlyList<PropertyDescriptor> BindableProperties(IComponent component)
    {
        PropertyDescriptorCollection all = TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]);
        string? defaultBinding = TypeDescriptor.GetAttributes(component)[typeof(DefaultBindingPropertyAttribute)] is DefaultBindingPropertyAttribute { Name: { } n } ? n : null;
        HashSet<string> bound = component is IBindableComponent bindable ? [.. bindable.DataBindings.Cast<Binding>().Select(b => b.PropertyName)] : [];
        return [.. all.Cast<PropertyDescriptor>()
            .Where(p => !p.IsReadOnly && (p.Name is "Text" or "Tag" || p.Name == defaultBinding || bound.Contains(p.Name) || p.Attributes[typeof(BindableAttribute)] is BindableAttribute { Bindable: true }))
            .OrderBy(p => p.Name, StringComparer.Ordinal)];
    }

    /// <summary>A binding as the grid shows it: "customerBindingSource - Name", or "(none)".</summary>
    internal static string BindingText(Binding? binding) => binding is null
        ? "(none)"
        : $"{(binding.DataSource is IComponent { Site.Name: { } source } ? source : binding.DataSource?.ToString())} - {binding.BindingMemberInfo.BindingMember}";

    /// <summary>The (DataBindings) row of one control: a row per bindable property, each with the binding picker.</summary>
    private static PropertyItem DataBindingsItem(IBindableComponent component)
    {
        // "(Advanced)" first, as Visual Studio lists it: the Formatting and Advanced Binding dialog.
        List<PropertyItem> children =
        [
            new PropertyItem(BindingPrefix + AdvancedRow, AdvancedRow, "", typeof(ControlBindingsCollection).FullName!, "", IsReadOnly: true, IsDefault: true, PropertyEditorKind.Modal)
            {
                Description = "The bindings of every property, with their formatting, null value and update mode.",
            },
        ];
        foreach (PropertyDescriptor property in BindableProperties(component))
        {
            Binding? binding = component.DataBindings[property.Name];
            children.Add(new PropertyItem(BindingPrefix + property.Name, property.DisplayName, "", typeof(Binding).FullName!, BindingText(binding), IsReadOnly: true, IsDefault: binding is null, PropertyEditorKind.DropDown)
            {
                Description = $"The data the {property.Name} property is bound to.",
            });
        }

        return new PropertyItem("DataBindings", "(DataBindings)", "Data", typeof(ControlBindingsCollection).FullName!, "", IsReadOnly: true, IsDefault: component.DataBindings.Count == 0, PropertyEditorKind.None)
        {
            Description = "The data bindings of the control: a property bound to a member of a data source.",
            Children = children,
        };
    }

    /// <summary>Writes what the Advanced dialog changed, in one undo step.</summary>
    internal static TextEdit? AdvancedBindingsChange(DesignerFile file, string componentId, AdvancedBindings bindings)
    {
        return file.Apply("Edit DataBindings", editor =>
        {
            foreach ((string property, BindingSpec spec) in bindings.Changed.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                editor.SetBinding(componentId, property, spec.Member is null || spec.Source is null
                    ? null
                    : DesignerCodeEditor.BindingCode(property, $"this.{spec.Source}", spec.Member, spec.FormattingEnabled, spec.UpdateMode.ToString(), spec.NullValue is null ? null : CodeValueWriter.Write(spec.NullValue), spec.FormatString));
            }
        });
    }

    /// <summary>Writes a binding picker's choice: the binding, after a new BindingSource when it is a project type's member.</summary>
    private static TextEdit? BindingChange(DesignerFile file, string componentId, BindingChoice choice, Binding? before)
    {
        return file.Apply($"Bind {choice.Property}", editor =>
        {
            if (choice.IsNone)
            {
                editor.SetBinding(componentId, choice.Property, null);
                return;
            }

            string source = choice.Source ?? BindingSourceName(file, choice.NewSourceType!);
            if (choice.Source is null)
            {
                editor.AddComponent(new NewComponent(source, "System.Windows.Forms.BindingSource", null, [("DataSource", $"typeof({CodeValueWriter.TypeName(choice.NewSourceType!)})")], "this.components", IsControl: false) { SupportsInitialize = true });
            }

            // A new member keeps the binding's formatting and update mode (set in the Advanced dialog).
            string code = before is null
                ? DesignerCodeEditor.BindingCode(choice.Property, $"this.{source}", choice.Member!)
                : DesignerCodeEditor.BindingCode(choice.Property, $"this.{source}", choice.Member!, before.FormattingEnabled, before.DataSourceUpdateMode.ToString(),
                    before.NullValue is null ? null : CodeValueWriter.Write(before.NullValue), before.FormatString);
            editor.SetBinding(componentId, choice.Property, code);
        });
    }
}
