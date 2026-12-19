// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary><c>session/initialize</c>: the first request of every connection.</summary>
public sealed record InitializeParams(int ProtocolVersion, double Dpr, ThemeKind Theme, HostName Host);

/// <summary><see cref="SurfaceBackground"/> is the opaque design-area color (#rrggbb) frames are composited over; the
/// client fills the area around the surface with it.</summary>
public sealed record InitializeResult(int ProtocolVersion, string ServerVersion, string SessionId, string SurfaceBackground);

/// <summary><c>session/setTheme</c>: the client's theme changed (the selector, or the IDE's theme).</summary>
public sealed record SetThemeParams(ThemeKind Theme);

/// <summary>The new design-area color (#rrggbb); every open document is sent again over it.</summary>
public sealed record SetThemeResult(string SurfaceBackground);

/// <summary>
///  <c>request/cancel</c> (client notification, protocol version 19): the client no longer waits for the request
///  <see cref="Id"/> of this connection. A request not yet started is dropped, a running one is asked to stop; either
///  answers <see cref="JsonRpc.RpcErrorCodes.RequestCancelled"/>. A request that cannot stop answers normally.
///  Only a request whose id is a number can be cancelled (JSON-RPC also allows strings; the designer's client numbers
///  its requests).
/// </summary>
public sealed record RequestCancelParams(long Id);

/// <summary>
///  <c>settings/changed</c> (client notification, protocol version 19): designer options kept by the IDE, applied to
///  every open document and to new ones. A null member is unchanged. <see cref="GridSize"/> is in design units, as
///  <see cref="GridSettings.Size"/>. <see cref="ModernCode"/> is the "Write modern C#" option: the code the designer
///  writes in a .Designer.cs file uses target-typed <c>new()</c>, method group event handlers and collection expressions
///  (on unless an IDE turns it off); off, it is Visual Studio's classic style.
/// </summary>
public sealed record SettingsChangedParams(double? GridSize = null, bool? SnapToGrid = null, bool? ModernCode = null);
