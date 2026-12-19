// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Protocol;

/// <summary>
///  The JSON shape of the protocol: camelCase members, null members omitted, enums as camelCase strings, and
///  serializers generated at compile time. Every contract in <see cref="RpcMethods.All"/> is registered here (a test
///  checks it).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RpcMessage))]
[JsonSerializable(typeof(InitializeParams))]
[JsonSerializable(typeof(InitializeResult))]
[JsonSerializable(typeof(DocumentRef))]
[JsonSerializable(typeof(ComponentRef))]
[JsonSerializable(typeof(ComponentsRef))]
[JsonSerializable(typeof(DocumentOpenParams))]
[JsonSerializable(typeof(DocumentOpenResult))]
[JsonSerializable(typeof(ViewportSetParams))]
[JsonSerializable(typeof(PointerInputParams))]
[JsonSerializable(typeof(KeyInputParams))]
[JsonSerializable(typeof(HitTestParams))]
[JsonSerializable(typeof(HitTestResult))]
[JsonSerializable(typeof(SelectionSetParams))]
[JsonSerializable(typeof(DragBeginParams))]
[JsonSerializable(typeof(DragPackage))]
[JsonSerializable(typeof(DragCommitParams))]
[JsonSerializable(typeof(DragSessionRef))]
[JsonSerializable(typeof(ComponentAddParams))]
[JsonSerializable(typeof(ComponentAddResult))]
[JsonSerializable(typeof(ClipboardPasteParams))]
[JsonSerializable(typeof(ClipboardPasteResult))]
[JsonSerializable(typeof(PropertyListResult))]
[JsonSerializable(typeof(PropertySetParams))]
[JsonSerializable(typeof(PropertyResetParams))]
[JsonSerializable(typeof(DocumentAttachResult))]
[JsonSerializable(typeof(EventListResult))]
[JsonSerializable(typeof(EventSetParams))]
[JsonSerializable(typeof(EventSetResult))]
[JsonSerializable(typeof(OutlineResult))]
[JsonSerializable(typeof(ComponentMoveParams))]
[JsonSerializable(typeof(ComponentSetDesignFlagsParams))]
[JsonSerializable(typeof(OutlineChangedParams))]
[JsonSerializable(typeof(PropertyOpenEditorParams))]
[JsonSerializable(typeof(PropertyOpenEditorResult))]
[JsonSerializable(typeof(ActionListResult))]
[JsonSerializable(typeof(ActionInvokeParams))]
[JsonSerializable(typeof(ToolboxListParams))]
[JsonSerializable(typeof(ToolboxListResult))]
[JsonSerializable(typeof(FrameAckParams))]
[JsonSerializable(typeof(GlyphsUpdateParams))]
[JsonSerializable(typeof(SelectionChangedParams))]
[JsonSerializable(typeof(DirtyChangedParams))]
[JsonSerializable(typeof(SourceChangedParams))]
[JsonSerializable(typeof(DocumentReloadParams))]
[JsonSerializable(typeof(DocumentSourceResult))]
[JsonSerializable(typeof(EditorShownParams))]
[JsonSerializable(typeof(DesignerOpenDocumentParams))]
[JsonSerializable(typeof(GuideListResult))]
[JsonSerializable(typeof(GuideSetParams))]
[JsonSerializable(typeof(GuideMoveParams))]
[JsonSerializable(typeof(ProjectFileParams))]
[JsonSerializable(typeof(DiagnosticsUpdateParams))]
[JsonSerializable(typeof(SurfaceSizeChangedParams))]
[JsonSerializable(typeof(ProjectBuildResult))]
[JsonSerializable(typeof(ProjectLoadedParams))]
[JsonSerializable(typeof(SelectionSelectRectParams))]
[JsonSerializable(typeof(SetThemeParams))]
[JsonSerializable(typeof(EditorClosedParams))]
[JsonSerializable(typeof(SetThemeResult))]
[JsonSerializable(typeof(CommandListResult))]
[JsonSerializable(typeof(CommandStatusResult))]
[JsonSerializable(typeof(CommandInvokeParams))]
[JsonSerializable(typeof(CommandsChangedParams))]
[JsonSerializable(typeof(RequestCancelParams))]
[JsonSerializable(typeof(ProjectBuildStateParams))]
[JsonSerializable(typeof(SettingsChangedParams))]
[JsonSerializable(typeof(DocumentReadOnlyParams))]
[JsonSerializable(typeof(DocumentLanguageChangedParams))]
[JsonSerializable(typeof(ProjectBuildProgressParams))]
[JsonSerializable(typeof(AdornerRef))]
[JsonSerializable(typeof(AdornerDragParams))]
[JsonSerializable(typeof(AdornerTextParams))]
[JsonSerializable(typeof(AdornerTextResult))]
[JsonSerializable(typeof(AdornerMenuResult))]
[JsonSerializable(typeof(AdornerMenuInvokeParams))]
[JsonSerializable(typeof(SurfacePopupsParams))]
[JsonSerializable(typeof(SnapLinesFlashParams))]
public sealed partial class ProtocolJsonContext : JsonSerializerContext;

/// <summary>Serialization helpers bound to <see cref="ProtocolJsonContext"/>.</summary>
public static class ProtocolJson
{
    public static JsonSerializerOptions Options => ProtocolJsonContext.Default.Options;

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, typeof(T), ProtocolJsonContext.Default);

    public static string Serialize(object? value, Type type) => JsonSerializer.Serialize(value, type, ProtocolJsonContext.Default);

    public static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value, typeof(T), ProtocolJsonContext.Default);

    public static T Deserialize<T>(string json)
        => (T)(JsonSerializer.Deserialize(json, typeof(T), ProtocolJsonContext.Default) ?? throw new JsonException("The JSON value is null."));

    public static object? Deserialize(JsonElement element, Type type) => element.Deserialize(type, ProtocolJsonContext.Default);

    public static object? Deserialize(string json, Type type) => JsonSerializer.Deserialize(json, type, ProtocolJsonContext.Default);
}
