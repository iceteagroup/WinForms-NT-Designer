// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Reflection;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="IEventBindingService"/>: the events of a designed component as properties whose value is the
///  name of the method the designer file wires to them, as the Events tab shows them (<c>event/list</c>). A designer
///  sets one inside a change the host records (a smart-tag method, an adorner's callback): the host writes the
///  <c>+=</c> statement with the rest of the change, as one transaction, and adds an empty method to the code-behind when
///  it has none of that name (as <c>event/set</c> does). The service cannot show the code: the IDE shows a handler when
///  the user wires it from the Events tab or double-clicks a component.
/// </summary>
public sealed partial class DocumentHost
{
    internal sealed class DesignEventBinding(LoadedDesign design, DesignerFile? file, DesignChanges changes) : IEventBindingService
    {
        private readonly List<EventWiring> _wirings = [];

        /// <summary>The event binding service of a design, or null.</summary>
        public static DesignEventBinding? Of(LoadedDesign? design) => design?.Container.Services.GetService(typeof(IEventBindingService)) as DesignEventBinding;

        /// <summary><c>button1_Click</c> (<c>Form1_Load</c> for the root), with a number when a method of the code has that name.</summary>
        public string CreateUniqueMethodName(IComponent component, EventDescriptor e)
        {
            ArgumentNullException.ThrowIfNull(component);
            ArgumentNullException.ThrowIfNull(e);
            string baseName = $"{(component == design.Root ? design.Code.ClassName : DesignGeometry.Name(design, component) ?? component.GetType().Name)}_{e.Name}";
            HashSet<string> taken = [.. Methods().Select(m => m.Name), .. _wirings.Select(w => w.Handler).OfType<string>()];
            string name = baseName;
            for (int n = 1; taken.Contains(name); n++)
            {
                name = baseName + n;
            }

            return name;
        }

        /// <summary>The methods of the code-behind whose parameters fit the event's delegate.</summary>
        public ICollection GetCompatibleMethods(EventDescriptor e)
        {
            ArgumentNullException.ThrowIfNull(e);
            ParameterInfo[] parameters = Parameters(e.EventType);
            return Methods().Where(m => Matches(m, parameters)).Select(m => m.Name).Distinct().ToArray();
        }

        public EventDescriptor? GetEvent(PropertyDescriptor property) => (property as EventProperty)?.Event;

        public PropertyDescriptorCollection GetEventProperties(EventDescriptorCollection events)
        {
            ArgumentNullException.ThrowIfNull(events);
            return new PropertyDescriptorCollection([.. events.Cast<EventDescriptor>().Select(GetEventProperty)], readOnly: true);
        }

        public PropertyDescriptor GetEventProperty(EventDescriptor e)
        {
            ArgumentNullException.ThrowIfNull(e);
            return new EventProperty(this, e);
        }

        /// <summary>False: a designer's code cannot move the IDE to the code (it shows a handler wired from the Events tab).</summary>
        public bool ShowCode() => false;

        /// <inheritdoc cref="ShowCode()"/>
        public bool ShowCode(int lineNumber) => false;

        /// <inheritdoc cref="ShowCode()"/>
        public bool ShowCode(IComponent component, EventDescriptor e) => false;

        /// <summary>The wirings set since the last call, for the host to write with the change they were set in.</summary>
        public IReadOnlyList<EventWiring> TakeWirings()
        {
            EventWiring[] wirings = [.. _wirings];
            _wirings.Clear();
            return wirings;
        }

        private IReadOnlyList<CodeMethod> Methods() => file?.CodeText is { } code ? file.Methods(code) : [];

        private string? Current(IComponent component, EventDescriptor e)
        {
            string? name = DesignGeometry.Name(design, component);
            return _wirings.LastOrDefault(w => w.Component == name && w.Event == e.Name) is { } set ? set.Handler : Handler(design, component, e.Name);
        }

        private void Set(IComponent component, EventDescriptor e, EventProperty property, string? handler)
        {
            if (!changes.IsRecording)
            {
                throw new InvalidOperationException("Event handlers are set only by a designer's change (a smart-tag method, an adorner's callback).");
            }

            string name = DesignGeometry.Name(design, component) is { } named && !DesignGeometry.IsPart(design, component)
                ? named
                : throw new ArgumentException("The component is not part of the design.", nameof(component));
            handler = string.IsNullOrEmpty(handler) ? null : handler;
            string? written = Handler(design, component, e.Name);
            string? before = Current(component, e);
            (string Type, string Name)[]? stub = null;
            if (handler is not null)
            {
                if (file is null || !file.IsMethodName(handler))
                {
                    throw new ArgumentException($"{handler} is not a valid method name.", nameof(handler));
                }

                ParameterInfo[] parameters = Parameters(e.EventType);
                CodeMethod? existing = Methods().FirstOrDefault(m => string.Equals(m.Name, handler, file.Names()));
                if (existing is not null && !Matches(existing, parameters))
                {
                    throw new ArgumentException($"{handler} exists with other parameters than {CSharpName(e.EventType)} takes.", nameof(handler));
                }

                if (existing is null)
                {
                    stub = file.CodeText is { } code
                        ? [.. parameters.Select(x => (TypeIn(file, code, x.ParameterType, design), x.Name ?? "arg"))]
                        : throw new InvalidOperationException("The form has no code file for the handler.");
                }

                handler = existing?.Name ?? handler;
            }

            changes.OnComponentChanging(component, property);
            _wirings.RemoveAll(w => w.Component == name && w.Event == e.Name);
            _wirings.Add(new EventWiring(name, e.Name, CSharpName(e.EventType), written, handler, stub));
            changes.OnComponentChanged(component, property, before, handler);
        }

        /// <summary>An event shown as a property: its value is the handler's name.</summary>
        internal sealed class EventProperty(DesignEventBinding service, EventDescriptor e) : PropertyDescriptor(e.Name, [.. e.Attributes.Cast<Attribute>()])
        {
            public EventDescriptor Event => e;

            public override Type ComponentType => e.ComponentType;

            public override bool IsReadOnly => false;

            public override Type PropertyType => typeof(string);

            public override TypeConverter Converter => new HandlerConverter(service, e);

            public override bool CanResetValue(object component) => component is IComponent c && service.Current(c, e) is not null;

            public override object? GetValue(object? component) => component is IComponent c ? service.Current(c, e) : null;

            public override void ResetValue(object component) => SetValue(component, null);

            public override void SetValue(object? component, object? value)
                => service.Set(component as IComponent ?? throw new ArgumentException("Not a component.", nameof(component)), e, this, value as string);

            public override bool ShouldSerializeValue(object component) => CanResetValue(component);
        }

        /// <summary>The compatible methods as the property's standard values.</summary>
        private sealed class HandlerConverter(DesignEventBinding service, EventDescriptor e) : StringConverter
        {
            public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

            public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(service.GetCompatibleMethods(e));
        }
    }

    /// <summary>
    ///  An event a designer wired or unwired: the component (the class's name for the root), the event, its delegate's type,
    ///  the method the source wires now and the one it should wire (null: none), and the stub's parameters when the
    ///  code-behind has no method of that name.
    /// </summary>
    internal sealed record EventWiring(string Component, string Event, string DelegateType, string? Written, string? Handler, (string Type, string Name)[]? Stub);

    /// <summary>Writes the wirings of a change: the <c>+=</c> statements in the designer file.</summary>
    private static void WriteWirings(DesignerCodeEditor editor, IReadOnlyList<EventWiring> wirings)
    {
        foreach (EventWiring w in wirings.Where(w => w.Written != w.Handler))
        {
            if (w.Written is not null)
            {
                editor.RemoveEventHandler(w.Component, w.Event, w.Written);
            }

            if (w.Handler is not null)
            {
                editor.AddEventHandler(w.Component, w.Event, w.DelegateType, w.Handler);
            }
        }
    }

    /// <summary>The code-behind with an empty method for each wiring whose method it does not have yet.</summary>
    private static Func<string, string>? StubsOf(DesignerFile file, IReadOnlyList<EventWiring> wirings)
    {
        List<EventWiring> stubs = [.. wirings.Where(w => w.Handler is not null && w.Stub is not null).DistinctBy(w => w.Handler)];
        return stubs.Count == 0 ? null : code => stubs.Aggregate(code, (text, w) => file.AddMethod(text, w.Handler!, w.Stub!).Text);
    }
}
