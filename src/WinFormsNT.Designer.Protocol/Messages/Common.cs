// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary>Enums travel as camelCase strings and integers are refused.</summary>
public sealed class CamelCaseEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    where TEnum : struct, Enum;

/// <summary>A point in design units (logical pixels at 100% for WinForms, DIPs for WPF).</summary>
public sealed record DesignPoint(double X, double Y);

/// <summary>A size in design units.</summary>
public sealed record DesignSize(double Width, double Height);

/// <summary>A rectangle in design units.</summary>
public sealed record DesignRect(double X, double Y, double Width, double Height);

/// <summary>Keyboard modifiers held during an input event.</summary>
public sealed record Modifiers(bool Shift = false, bool Ctrl = false, bool Alt = false, bool Meta = false);

[JsonConverter(typeof(CamelCaseEnumConverter<ThemeKind>))]
public enum ThemeKind
{
    Light,
    Dark,
    HighContrast,
}

/// <summary>The IDE adapter that launched the server (mirrors the <c>--host</c> switch).</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<HostName>))]
public enum HostName
{
    Standalone,
    Vs,
    Vscode,
    Rider,
}

[JsonConverter(typeof(CamelCaseEnumConverter<DiagnosticSeverity>))]
public enum DiagnosticSeverity
{
    Error,
    Warning,
    Info,
}

/// <summary>A problem found while loading, rendering or saving (also reported for failing third-party designers).</summary>
public sealed record Diagnostic(DiagnosticSeverity Severity, string Code, string Message)
{
    public string? Path { get; init; }

    /// <summary>1-based line in <see cref="Path"/>.</summary>
    public int? Line { get; init; }

    /// <summary>1-based column in <see cref="Path"/>.</summary>
    public int? Column { get; init; }

    public string? ComponentId { get; init; }
}

/// <summary>Parameters that only name a document.</summary>
public sealed record DocumentRef(int DocumentId);

/// <summary>Parameters that name one component of a document.</summary>
public sealed record ComponentRef(int DocumentId, string ComponentId);

/// <summary>Parameters that name several components of a document.</summary>
public sealed record ComponentsRef(int DocumentId, IReadOnlyList<string> ComponentIds);
