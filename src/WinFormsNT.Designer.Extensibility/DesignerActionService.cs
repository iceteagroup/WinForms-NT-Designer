// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;

namespace WinFormsNT.Design;

/// <summary>
///  The smart-tag lists of the design's components, as Visual Studio's
///  <c>System.ComponentModel.Design.DesignerActionService</c>: a designer reaches it with
///  <c>GetService(typeof(DesignerActionService))</c>. A component's smart tag shows its designer's
///  <see cref="ComponentDesigner.ActionLists"/> followed by the lists added here. The design is loaded again after every
///  change: lists added here belong to that load, so a designer adds them again when it is initialized. Since API
///  level 4.
/// </summary>
public abstract class DesignerActionService
{
    /// <summary>The lists the component's smart tag shows: its designer's, then those added here.</summary>
    /// <param name="component">A component of the design.</param>
    /// <returns>The lists, in order.</returns>
    public abstract IReadOnlyList<DesignerActionList> GetComponentActions(IComponent component);

    /// <summary>Adds a list to the component's smart tag (after its designer's lists).</summary>
    /// <param name="component">A component of the design.</param>
    /// <param name="actionList">The list.</param>
    public abstract void Add(IComponent component, DesignerActionList actionList);

    /// <summary>Removes a list added with <see cref="Add"/>.</summary>
    /// <param name="component">The component.</param>
    /// <param name="actionList">The list.</param>
    public abstract void Remove(IComponent component, DesignerActionList actionList);

    /// <summary>Whether lists were added to the component with <see cref="Add"/>.</summary>
    /// <param name="component">The component.</param>
    /// <returns>True when it has added lists.</returns>
    public abstract bool Contains(IComponent component);
}

/// <summary>
///  The smart-tag panel, as Visual Studio's <c>System.ComponentModel.Design.DesignerActionUIService</c>: a designer
///  reaches it with <c>GetService(typeof(DesignerActionUIService))</c>. The page lists a component's smart tag again
///  after every change made from it, so <see cref="Refresh"/> has nothing to do; whether the panel is open is the page's
///  own state, which a designer's code does not change (<see cref="ShowUI"/> and <see cref="HideUI"/> are accepted and
///  change nothing). A new component's smart tag opens by itself when one of its lists says
///  <see cref="DesignerActionList.AutoShow"/>. Since API level 4.
/// </summary>
public abstract class DesignerActionUIService
{
    /// <summary>Asks for the component's smart-tag panel to open.</summary>
    /// <param name="component">The component.</param>
    public abstract void ShowUI(IComponent component);

    /// <summary>Asks for the component's smart-tag panel to close.</summary>
    /// <param name="component">The component.</param>
    public abstract void HideUI(IComponent component);

    /// <summary>Asks for the component's smart tag to be listed again.</summary>
    /// <param name="component">The component.</param>
    public abstract void Refresh(IComponent component);
}
