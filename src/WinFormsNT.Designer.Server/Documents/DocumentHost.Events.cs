// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Events (Phase 7.2): <c>event/list</c> gives a component's events with the handler wired to each; <c>event/set</c>
///  wires a method, creating a stub in the code-behind file when it does not exist, as one transaction over both files
///  (the designer file's <c>+=</c> statement and the method). A double click on the surface sets the default event.
/// </summary>
public sealed partial class DocumentHost
{
    private void RegisterEvents(RpcSession session)
    {
        session.Handle<ComponentRef, EventListResult>(RpcMethods.EventList, ListEventsAsync);
        session.Handle<EventSetParams, EventSetResult>(RpcMethods.EventSet, SetEventAsync);
    }

    private async ValueTask<EventListResult?> ListEventsAsync(ComponentRef? parameters, CancellationToken cancellationToken)
    {
        (_, DesignerFile file) = Editable(parameters!.DocumentId);
        return await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent component = Component(design, parameters.ComponentId);
            IReadOnlyList<CodeMethod> methods = file.CodeText is { } code ? file.Methods(code) : [];
            List<EventItem> events = [];
            bool readOnly = DesignGeometry.IsReadOnlyInherited(design, component);
            foreach (EventDescriptor e in TypeDescriptor.GetEvents(component, [BrowsableAttribute.Yes]))
            {
                ParameterInfo[] parameters = Parameters(e.EventType);
                events.Add(new EventItem(e.Name, e.DisplayName, e.Category, CSharpName(e.EventType))
                {
                    Description = string.IsNullOrEmpty(e.Description) ? null : e.Description,
                    Handler = Handler(design, component, e.Name),
                    Compatible = [.. methods.Where(m => Matches(m, parameters)).Select(m => m.Name).Distinct()],
                    IsReadOnly = readOnly,
                });
            }

            return new EventListResult(events);
        }).ConfigureAwait(false);
    }

    private async ValueTask<EventSetResult?> SetEventAsync(EventSetParams? parameters, CancellationToken cancellationToken)
    {
        EventSetParams p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        RefuseReadOnlyInherited(file, [p.ComponentId]);
        string? handler = null;
        if (document.ReadOnlyReason is { } reason)
        {
            // A read-only document: going to the handler the event has changes nothing and is still answered (a double
            // click while debugging shows the code); a new handler, another one or none is an edit.
            string? current = p.Handler is null ? null : await _ui.InvokeAsync(() =>
            {
                LoadedDesign design = file.Design!;
                IComponent component = Component(design, p.ComponentId);
                EventDescriptor? e = p.EventName.Length == 0 ? TypeDescriptor.GetDefaultEvent(component) : TypeDescriptor.GetEvents(component)[p.EventName];
                return e is null ? null : Handler(design, component, e.Name);
            }).ConfigureAwait(false);
            int at = current is not null && (p.Handler!.Length == 0 || p.Handler == current) && file.CodeText is { } text
                ? file.Methods(text).FirstOrDefault(m => string.Equals(m.Name, current, file.Names()))?.BodyLine ?? 0
                : 0;
            return at > 0 ? new EventSetResult(current, file.CodePath, at) : throw ReadOnly(reason);
        }

        await EditAsync(p.DocumentId, f =>
        {
            (TextEdit? edit, string? name) = EventChange(f, p);
            handler = name;
            return edit;
        }, cancellationToken).ConfigureAwait(false);

        // Where the method is, for the host to show the code.
        int line = handler is not null && file.CodeText is { } code ? file.Methods(code).FirstOrDefault(m => string.Equals(m.Name, handler, file.Names()))?.BodyLine ?? 0 : 0;
        return new EventSetResult(handler, handler is null ? null : file.CodePath, line);
    }

    /// <summary>The transaction of <c>event/set</c>, and the handler the event ends up with.</summary>
    private (TextEdit? Edit, string? Handler) EventChange(DesignerFile file, EventSetParams p)
    {
        (string Component, string Event, string? Current, string DelegateType, (string Type, string Name)[] Parameters, bool Exists, string Name)? plan = _ui.InvokeAsync<(string, string, string?, string, (string, string)[], bool, string)?>(() =>
        {
            LoadedDesign design = file.Design!;
            IComponent component = Component(design, p.ComponentId);
            EventDescriptor e = (p.EventName.Length == 0 ? TypeDescriptor.GetDefaultEvent(component) : TypeDescriptor.GetEvents(component)[p.EventName])
                ?? throw new RpcException(RpcErrorCodes.InvalidParams, p.EventName.Length == 0 ? $"{p.ComponentId} has no default event." : $"{p.ComponentId} has no event {p.EventName}.");
            string? current = Handler(design, component, e.Name);
            if (p.Handler is null)
            {
                return current is null ? null : (p.ComponentId, e.Name, current, "", [], true, "");
            }

            string className = design.Code.ClassName;
            string name = p.Handler.Length > 0 ? p.Handler : current ?? $"{(component == design.Root ? className : p.ComponentId)}_{e.Name}";
            if (!file.IsMethodName(name))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} is not a valid method name.");
            }

            string? code = file.CodeText;
            CodeMethod? existing = code is null ? null : file.Methods(code).FirstOrDefault(m => string.Equals(m.Name, name, file.Names()));
            // A VB handler keeps its declared spelling (the event is wired to the method as it is written).
            name = existing?.Name ?? name;
            ParameterInfo[] parameters = Parameters(e.EventType);
            if (existing is not null && !Matches(existing, parameters))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} exists with other parameters than {CSharpName(e.EventType)} takes.");
            }

            if (existing is null && code is null)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, "The form has no code file for the handler.");
            }

            (string, string)[] stub = existing is not null ? [] : [.. parameters.Select(x => (TypeIn(file, code!, x.ParameterType, design), x.Name ?? "arg"))];
            return (p.ComponentId, e.Name, current, CSharpName(e.EventType), stub, existing is not null, name);
        }).GetAwaiter().GetResult();

        if (plan is not { } q)
        {
            return (null, null);
        }

        if (p.Handler is null)
        {
            return (file.Apply($"Remove {q.Component}.{q.Event} handler", editor => editor.RemoveEventHandler(q.Component, q.Event, q.Current!)), null);
        }

        if (string.Equals(q.Current, q.Name, file.Names()) && q.Exists)
        {
            // Already wired to that method: nothing to change (the host shows the code).
            return (null, q.Name);
        }

        string className = file.Editor.Code.ClassName;
        TextEdit? edit = file.Apply($"{q.Component}.{q.Event} handler", editor =>
        {
            if (q.Current is not null && q.Current != q.Name)
            {
                editor.RemoveEventHandler(q.Component, q.Event, q.Current);
            }

            if (q.Current != q.Name)
            {
                editor.AddEventHandler(q.Component, q.Event, q.DelegateType, q.Name);
            }
        }, q.Exists ? null : code => file.AddMethod(code, q.Name, q.Parameters).Text);
        return (edit, q.Name);
    }

    /// <summary>The method the designer file wires to the component's event, or null.</summary>
    private static string? Handler(LoadedDesign design, IComponent component, string eventName)
    {
        string name = component == design.Root ? "this" : DesignGeometry.Name(design, component) ?? "";
        return design.Events.FirstOrDefault(b => (b.Component == name || (name == "this" && b.Component == design.Code.ClassName)) && b.Event == eventName)?.Handler;
    }

    private static ParameterInfo[] Parameters(Type delegateType) => delegateType.GetMethod("Invoke")?.GetParameters() ?? [];

    /// <summary>
    ///  Whether a method's parameters (as written) are the delegate's types, by name with or without namespace. A nullable
    ///  annotation on a reference type (<c>object? sender</c>) is the same type: only a value type's <c>?</c> is another one.
    /// </summary>
    internal static bool Matches(CodeMethod method, ParameterInfo[] parameters)
        => method.ParameterTypes.Count == parameters.Length
            && method.ParameterTypes.Zip(parameters).All(pair => Written(pair.First, pair.Second.ParameterType) is var written
                && (written == CSharpName(pair.Second.ParameterType) || written == ShortName(pair.Second.ParameterType) || (pair.Second.ParameterType == typeof(object) && written == "object")));

    /// <summary>A parameter type as written, without <c>global::</c>, spaces and a reference type's nullable annotation.</summary>
    private static string Written(string written, Type type)
    {
        written = written.Replace("global::", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        return !type.IsValueType && written.EndsWith('?') ? written[..^1] : written;
    }

    /// <summary>A parameter's type as the stub writes it: short when the code file sees the namespace, else full.</summary>
    private static string TypeIn(DesignerFile file, string code, Type type, LoadedDesign design)
        => type == typeof(object) ? "object"
            : type.Namespace is { } ns && !type.IsGenericType && file.Imports(code, ns, file.ProjectImports) ? ShortName(type) : CSharpName(type);

    private static string ShortName(Type type) => type.Name;

    /// <summary>A type's name in C# (namespace, nested types with dots, generic arguments).</summary>
    private static string CSharpName(Type type)
    {
        if (!type.IsGenericType)
        {
            return (type.FullName ?? type.Name).Replace('+', '.');
        }

        string name = (type.GetGenericTypeDefinition().FullName ?? type.Name).Replace('+', '.');
        name = name[..name.IndexOf('`', StringComparison.Ordinal)];
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(CSharpName))}>";
    }
}
