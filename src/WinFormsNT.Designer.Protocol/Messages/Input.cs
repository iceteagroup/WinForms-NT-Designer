// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

[JsonConverter(typeof(CamelCaseEnumConverter<PointerEventKind>))]
public enum PointerEventKind
{
    Down,
    Move,
    Up,
    Wheel,
    Leave,
}

[JsonConverter(typeof(CamelCaseEnumConverter<PointerButton>))]
public enum PointerButton
{
    None,
    Left,
    Middle,
    Right,
}

/// <summary><c>input/pointer</c>: a pointer event the client does not handle locally. Coordinates in design units.</summary>
public sealed record PointerInputParams(
    int DocumentId,
    PointerEventKind Kind,
    DesignPoint Position,
    PointerButton Button,
    Modifiers Modifiers,
    int ClickCount = 0,
    double DeltaX = 0,
    double DeltaY = 0)
{
    /// <summary>
    ///  The number of the last <c>surface/popups</c> of this editor the page had applied when the event happened
    ///  (<see cref="SurfacePopupsParams.Version"/>; 0 before the first; protocol version 22). The server gives a
    ///  press to what the page showed under it: a press on the place of a popup the page still drew, or did not draw
    ///  yet, is not given to what is there now. Absent: the page is taken to show what it was last told.
    /// </summary>
    public int? PopupsVersion { get; init; }
}

[JsonConverter(typeof(CamelCaseEnumConverter<KeyEventKind>))]
public enum KeyEventKind
{
    Down,
    Up,
}

/// <summary><c>input/key</c>: <see cref="Key"/> and <see cref="Code"/> are the DOM <c>KeyboardEvent.key</c> and
/// <c>KeyboardEvent.code</c> values.</summary>
public sealed record KeyInputParams(int DocumentId, KeyEventKind Kind, string Key, string Code, Modifiers Modifiers);
