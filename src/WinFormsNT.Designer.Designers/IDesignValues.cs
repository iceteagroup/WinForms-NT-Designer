// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  A service of the design for the built-in designers: the values the design keeps without applying them.
///  While designing, <c>Visible</c> and <c>Enabled</c> of every component are not applied (a hidden or disabled
///  control could not be designed), so the component's own property answers true whatever the code says. A designer
///  that shows such a value (the Enabled mark in a strip item's menu) asks here. It is internal, seen by the designer
///  server only (which implements it): not part of the public API (<c>WinFormsNT.Designer.Extensibility</c>), so a vendor's
///  designer cannot use it. Whether the public API gets such a member is for the contracts' merge.
/// </summary>
internal interface IDesignValues
{
    /// <summary>The value of a property as the form's code has it: the value kept for one that is not applied while designing, the component's own otherwise.</summary>
    /// <param name="component">A designed component.</param>
    /// <param name="property">The property's name.</param>
    /// <returns>The value, or null when the component has no such property.</returns>
    object? GetValue(IComponent component, string property);

    /// <summary>
    ///  Whether the design is shown in a language other than the default: its structure is the default
    ///  language's, so nothing is added, removed or put in another order. A designer offers nothing that would.
    /// </summary>
    bool StructureFixed { get; }

    /// <summary>How a component of the design comes from the base class: not, inherited, or inherited read-only.</summary>
    /// <param name="component">A designed component.</param>
    /// <returns>Its inheritance level; the root is never inherited.</returns>
    InheritanceLevel InheritanceOf(IComponent component);

    /// <summary>
    ///  The items the base class puts first into a collection of an inherited component: this form adds after
    ///  them and cannot put anything before or among them. Null when the component is not inherited or the collection
    ///  could not be read (then nothing is added to it here).
    /// </summary>
    /// <param name="component">A designed component.</param>
    /// <param name="property">The collection's property.</param>
    /// <returns>The base's items, in order, or null.</returns>
    IReadOnlyList<object?>? BaseItems(IComponent component, string property);
}

/// <summary>
///  A built-in designer's say over the host's rule that no input adorner is offered on an inherited control or for an
///  inherited component: those it names are offered all the same, because what they do can be written
///  in the derived form (a strip's "Type Here" adds after the base class's items). Internal, as
///  <see cref="IDesignValues"/> is: a vendor's designer keeps the rule.
/// </summary>
internal interface IInheritedAdorners
{
    /// <summary>Whether <paramref name="adorner"/>, one of the designer's current input adorners, is offered although its control or component is inherited.</summary>
    /// <param name="adorner">An adorner the designer returned from its last <c>InputAdorners</c>.</param>
    /// <returns>True to offer it (a locked control still offers none).</returns>
    bool OfferedWhenInherited(InputAdorner adorner);
}
