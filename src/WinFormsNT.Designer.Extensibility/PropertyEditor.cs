// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;

namespace WinFormsNT.Design;

/// <summary>How a property editor is shown.</summary>
public enum PropertyEditorStyle
{
    /// <summary>Below the property, closing when the user clicks elsewhere.</summary>
    DropDown,

    /// <summary>In a dialog the user closes with its own buttons.</summary>
    Modal,
}

/// <summary>
///  A property editor (the designer's equivalent of a UITypeEditor): a winforms-nt control the designer server shows as
///  a surface of its own and streams to the client, in every IDE, with no web or IDE code. A property names it
///  with <c>[Editor("Type, Assembly.Design", typeof(PropertyEditor))]</c>; the editor ends by calling
///  <see cref="PropertyEditorContext.Commit"/> or <see cref="PropertyEditorContext.Cancel"/>.
/// </summary>
public abstract class PropertyEditor
{
    /// <summary>The name of this base type, for the second argument of <see cref="EditorAttribute"/>.</summary>
    public const string BaseTypeName = "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility";

    /// <summary>How the editor is shown (a drop-down by default).</summary>
    /// <param name="context">The property being edited.</param>
    /// <returns>The style.</returns>
    public virtual PropertyEditorStyle GetStyle(PropertyEditorContext context) => PropertyEditorStyle.DropDown;

    /// <summary>Creates the editor's control. Its size is the surface's size.</summary>
    /// <param name="context">The property being edited, its value, and how to end the edit.</param>
    /// <returns>A winforms-nt control.</returns>
    public abstract Control CreateEditor(PropertyEditorContext context);
}

/// <summary>The property an editor edits, and how the editor ends the edit.</summary>
public sealed class PropertyEditorContext
{
    private readonly Action<object?> _commit;
    private readonly Action _cancel;

    /// <summary>Creates a context (the host does).</summary>
    /// <param name="component">The component whose property is edited.</param>
    /// <param name="property">The property.</param>
    /// <param name="commit">What committing a value does.</param>
    /// <param name="cancel">What cancelling does.</param>
    public PropertyEditorContext(IComponent component, PropertyDescriptor property, Action<object?> commit, Action cancel)
    {
        Component = component ?? throw new ArgumentNullException(nameof(component));
        Property = property ?? throw new ArgumentNullException(nameof(property));
        _commit = commit ?? throw new ArgumentNullException(nameof(commit));
        _cancel = cancel ?? throw new ArgumentNullException(nameof(cancel));
    }

    /// <summary>The component whose property is edited.</summary>
    public IComponent Component { get; }

    /// <summary>The property.</summary>
    public PropertyDescriptor Property { get; }

    /// <summary>The property's value when the editor opened.</summary>
    public object? Value => Property.GetValue(Component);

    /// <summary>Ends the edit with a new value, written to the source as one undoable change.</summary>
    /// <param name="value">The new value.</param>
    public void Commit(object? value) => _commit(value);

    /// <summary>Ends the edit without a change.</summary>
    public void Cancel() => _cancel();
}
