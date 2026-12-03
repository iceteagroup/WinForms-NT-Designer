// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary>The result of <c>project/build</c>: the build's diagnostics and the generation now loaded.</summary>
public sealed record ProjectBuildResult(bool Succeeded, int Generation, double DurationMs, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
///  <c>project/loaded</c> (server notification): the project's assemblies were (re)loaded, after a build by the server
///  or by the IDE. Documents that use the project's types have been recreated with the new generation.
/// </summary>
public sealed record ProjectLoadedParams(int Generation, string AssemblyName, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
///  <c>project/buildState</c> (client notification, protocol version 19): the IDE's own build began or ended. While
///  one runs the server holds its reload of the project's output until the build's end.
/// </summary>
public sealed record ProjectBuildStateParams(bool Building);

/// <summary>Where a build of the project by the server is.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<BuildPhase>))]
public enum BuildPhase
{
    Evaluating,
    Building,
    Loading,
    Done,
    Cancelled,
}

/// <summary>
///  <c>project/buildProgress</c> (server notification, protocol version 19): the progress of a build by the server
///  (project/build, the first build, a rebuild after source changes). <see cref="Project"/> is the name of the project
///  being built; <see cref="Succeeded"/> is set with <see cref="BuildPhase.Done"/>. Never carries source or output lines.
/// </summary>
public sealed record ProjectBuildProgressParams(BuildPhase Phase, double ElapsedMs, string? Project = null, bool? Succeeded = null);
