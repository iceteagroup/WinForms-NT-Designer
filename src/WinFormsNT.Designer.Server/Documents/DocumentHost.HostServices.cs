// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.ComponentModel.Design.Serialization;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design-time services that stand for what the designer does itself, bridged to it on the server: menu commands
///  (<see cref="IMenuCommandService"/>: a standard command a designer invokes runs the designer's own command once the
///  callback's change has been written), designer serialization (<see cref="IDesignerSerializationService"/>: the
///  Copy command's copy, pasted as Paste does) and the smart-tag services (<see cref="DesignerActionService"/>,
///  <see cref="DesignerActionUIService"/>). The page shows no designer commands or verbs: nothing here needs it.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The standard commands that are the designer's own, by the id of its command (command/invoke).</summary>
    private static readonly Dictionary<CommandID, string> s_standardCommands = new()
    {
        [StandardCommands.Undo] = UndoCommand,
        [StandardCommands.Redo] = RedoCommand,
        [StandardCommands.Delete] = DeleteCommand,
        [StandardCommands.Cut] = CutCommand,
        [StandardCommands.Copy] = CopyCommand,
        [StandardCommands.Paste] = PasteCommand,
        [StandardCommands.SelectAll] = SelectAllCommand,
        [StandardCommands.AlignLeft] = "format.alignLefts",
        [StandardCommands.AlignHorizontalCenters] = "format.alignCenters",
        [StandardCommands.AlignRight] = "format.alignRights",
        [StandardCommands.AlignTop] = "format.alignTops",
        [StandardCommands.AlignVerticalCenters] = "format.alignMiddles",
        [StandardCommands.AlignBottom] = "format.alignBottoms",
        [StandardCommands.AlignToGrid] = "format.alignToGrid",
        [StandardCommands.SizeToControlWidth] = "format.makeSameWidth",
        [StandardCommands.SizeToControlHeight] = "format.makeSameHeight",
        [StandardCommands.SizeToControl] = "format.makeSameSize",
        [StandardCommands.SizeToGrid] = SizeToGridCommand,
        [StandardCommands.HorizSpaceMakeEqual] = "format.horizontalSpacingEqual",
        [StandardCommands.HorizSpaceIncrease] = "format.horizontalSpacingIncrease",
        [StandardCommands.HorizSpaceDecrease] = "format.horizontalSpacingDecrease",
        [StandardCommands.HorizSpaceConcatenate] = "format.horizontalSpacingRemove",
        [StandardCommands.VertSpaceMakeEqual] = "format.verticalSpacingEqual",
        [StandardCommands.VertSpaceIncrease] = "format.verticalSpacingIncrease",
        [StandardCommands.VertSpaceDecrease] = "format.verticalSpacingDecrease",
        [StandardCommands.VertSpaceConcatenate] = "format.verticalSpacingRemove",
        [StandardCommands.CenterHorizontally] = "format.centerHorizontally",
        [StandardCommands.CenterVertically] = "format.centerVertically",
        [StandardCommands.BringToFront] = "format.bringToFront",
        [StandardCommands.SendToBack] = "format.sendToBack",
        [StandardCommands.LockControls] = LockControlsCommand,
        [StandardCommands.TabOrder] = TabOrderCommand,
        [StandardCommands.SnapToGrid] = SnapToGridCommand,
    };

    /// <summary>Gives a loaded design the services bridged to the designer's own commands, clipboard and smart tag.</summary>
    private void PrepareHostServices(LoadedDesign design, DesignerFile file)
    {
        DesignMenuCommands commands = new(design);
        design.Container.Services.AddService(typeof(IMenuCommandService), commands);
        design.Container.Services.AddService(typeof(IDesignerSerializationService), new DesignSerialization(design, file, _registry.Clipboard, commands));
        design.Container.Services.AddService(typeof(DesignerActionService), new DesignActions(design));
        design.Container.Services.AddService(typeof(DesignerActionUIService), new DesignActionUi());
    }

    /// <summary>Runs the designer's commands a callback asked for (<see cref="DesignMenuCommands"/>), each as a change of its own.</summary>
    private async Task RunRequestedCommandsAsync(int documentId, DesignerRun run)
    {
        foreach (string command in run.Commands)
        {
            try
            {
                await InvokeCommandAsync(new CommandInvokeParams(documentId, command), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Rpc.RpcException ex)
            {
                await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, $"{command}: {ex.Message}")]).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///  The design's <see cref="IMenuCommandService"/>: the commands and verbs designers add, the primary selection's
    ///  designer's verbs, and <see cref="GlobalInvoke(CommandID)"/>, which runs a command a designer added, or asks the
    ///  host to run its own command for a standard one once the callback's change has been written. UI thread.
    /// </summary>
    internal sealed class DesignMenuCommands(LoadedDesign design) : IMenuCommandService
    {
        private readonly Dictionary<CommandID, MenuCommand> _commands = [];
        private readonly List<DesignerVerb> _verbs = [];
        private readonly List<string> _requests = [];

        /// <summary>The menu command service of a design, or null.</summary>
        public static DesignMenuCommands? Of(LoadedDesign? design) => design?.Container.Services.GetService(typeof(IMenuCommandService)) as DesignMenuCommands;

        /// <summary>The verbs added, then the primary selection's designer's.</summary>
        public DesignerVerbCollection Verbs
        {
            get
            {
                DesignerVerbCollection verbs = [.. _verbs];
                if (DesignSelection.Of(design)?.PrimarySelection is IComponent primary)
                {
                    foreach (DesignerVerb verb in ComponentDesigners.Call<ComponentDesigner, DesignerVerb[]>(design, primary, d => [.. d.Verbs.Cast<DesignerVerb>()]))
                    {
                        verbs.Add(verb);
                    }
                }

                return verbs;
            }
        }

        public void AddCommand(MenuCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (!_commands.TryAdd(command.CommandID ?? throw new ArgumentException("The command has no id.", nameof(command)), command))
            {
                throw new InvalidOperationException($"A command with the id {command.CommandID} is already added.");
            }
        }

        public void RemoveCommand(MenuCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (command.CommandID is { } id && _commands.TryGetValue(id, out MenuCommand? added) && ReferenceEquals(added, command))
            {
                _commands.Remove(id);
            }
        }

        public MenuCommand? FindCommand(CommandID commandID)
        {
            ArgumentNullException.ThrowIfNull(commandID);
            return _commands.GetValueOrDefault(commandID) ?? Verbs.Cast<DesignerVerb>().FirstOrDefault(v => commandID.Equals(v.CommandID));
        }

        public void AddVerb(DesignerVerb verb)
        {
            ArgumentNullException.ThrowIfNull(verb);
            if (!_verbs.Contains(verb))
            {
                _verbs.Add(verb);
            }
        }

        public void RemoveVerb(DesignerVerb verb)
        {
            ArgumentNullException.ThrowIfNull(verb);
            _verbs.Remove(verb);
        }

        public bool GlobalInvoke(CommandID commandID) => Invoke(commandID, null, withArgument: false);

        public bool GlobalInvoke(CommandID commandID, object arg) => Invoke(commandID, arg, withArgument: true);

        /// <summary>Shows nothing: the page has no menu of designer commands.</summary>
        public void ShowContextMenu(CommandID menuID, int x, int y)
        {
        }

        /// <summary>Asks the host to run one of its commands once the callback's change has been written.</summary>
        public void Request(string command) => _requests.Add(command);

        /// <summary>The commands asked for since the last call.</summary>
        public IReadOnlyList<string> TakeRequests()
        {
            string[] requests = [.. _requests];
            _requests.Clear();
            return requests;
        }

        private bool Invoke(CommandID commandID, object? arg, bool withArgument)
        {
            ArgumentNullException.ThrowIfNull(commandID);
            if (FindCommand(commandID) is { } command)
            {
                if (withArgument)
                {
                    command.Invoke(arg!);
                }
                else
                {
                    command.Invoke();
                }

                return true;
            }

            if (s_standardCommands.TryGetValue(commandID, out string? own))
            {
                Request(own);
                return true;
            }

            return false;
        }
    }

    /// <summary>What <see cref="DesignSerialization.Serialize"/> returns: the Copy command's copy of the components.</summary>
    internal sealed record SerializedComponents(IReadOnlyList<ClipboardComponent> Items, string Source);

    /// <summary>
    ///  The design's <see cref="IDesignerSerializationService"/>: <see cref="Serialize"/> copies components as the Copy
    ///  command does (the code that creates them, with their designed descendants); <see cref="Deserialize"/> puts such
    ///  a copy on the designer's clipboard and asks the host to paste it once the callback's change has been written (a
    ///  change of its own), and returns no objects: the components are created by the paste. UI thread.
    /// </summary>
    internal sealed class DesignSerialization(LoadedDesign design, DesignerFile file, DesignClipboard clipboard, DesignMenuCommands commands) : IDesignerSerializationService
    {
        public object Serialize(ICollection objects)
        {
            ArgumentNullException.ThrowIfNull(objects);
            List<string> names = [];
            foreach (object o in objects)
            {
                names.Add(o is IComponent c && DesignGeometry.Name(design, c) is { } name && !DesignGeometry.IsPart(design, c)
                    ? name
                    : throw new ArgumentException("An object to serialize is not a component of the design.", nameof(objects)));
            }

            return new SerializedComponents(Copies(file, names), file.DesignerPath);
        }

        public ICollection Deserialize(object serializationData)
        {
            if (serializationData is not SerializedComponents copy)
            {
                throw new ArgumentException("The data was not serialized by this service.", nameof(serializationData));
            }

            if (copy.Items.Count > 0)
            {
                clipboard.Set(copy.Items, copy.Source);
                commands.Request(PasteCommand);
            }

            return Array.Empty<object>();
        }
    }

    /// <summary>The design's <see cref="DesignerActionService"/>: the designers' lists and those added for this load. UI thread.</summary>
    internal sealed class DesignActions(LoadedDesign design) : DesignerActionService
    {
        private readonly Dictionary<IComponent, List<DesignerActionList>> _added = [];

        /// <summary>The lists added to a component of a design, or none.</summary>
        public static IReadOnlyList<DesignerActionList> Added(LoadedDesign design, IComponent component)
            => design.Container.Services.GetService(typeof(DesignerActionService)) is DesignActions actions && actions._added.TryGetValue(component, out List<DesignerActionList>? lists) ? lists : [];

        public override IReadOnlyList<DesignerActionList> GetComponentActions(IComponent component)
        {
            ArgumentNullException.ThrowIfNull(component);
            return ComponentDesigners.ActionLists(design, component);
        }

        public override void Add(IComponent component, DesignerActionList actionList)
        {
            ArgumentNullException.ThrowIfNull(component);
            ArgumentNullException.ThrowIfNull(actionList);
            if (DesignGeometry.Name(design, component) is null)
            {
                throw new ArgumentException("The component is not part of the design.", nameof(component));
            }

            if (!_added.TryGetValue(component, out List<DesignerActionList>? lists))
            {
                _added[component] = lists = [];
            }

            if (!lists.Contains(actionList))
            {
                lists.Add(actionList);
            }
        }

        public override void Remove(IComponent component, DesignerActionList actionList)
        {
            ArgumentNullException.ThrowIfNull(component);
            if (_added.TryGetValue(component, out List<DesignerActionList>? lists) && lists.Remove(actionList) && lists.Count == 0)
            {
                _added.Remove(component);
            }
        }

        public override bool Contains(IComponent component) => component is not null && _added.ContainsKey(component);
    }

    /// <summary>
    ///  The design's <see cref="DesignerActionUIService"/>: the page lists a smart tag again after every change made from
    ///  it, and whether the panel is open is the page's own state, so each request is accepted and changes nothing.
    /// </summary>
    internal sealed class DesignActionUi : DesignerActionUIService
    {
        public override void ShowUI(IComponent component)
        {
        }

        public override void HideUI(IComponent component)
        {
        }

        public override void Refresh(IComponent component)
        {
        }
    }
}
