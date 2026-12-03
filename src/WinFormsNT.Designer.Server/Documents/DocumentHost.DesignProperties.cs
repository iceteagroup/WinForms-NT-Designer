// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using Microsoft.Extensions.Logging;
using System.Reflection;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design-time rows the source itself answers: <c>Modifiers</c> is the
///  access of the component's field declaration; <c>GenerateMember</c> says whether it has a field at all, or is a local
///  of InitializeComponent. No metadata is kept: the designer file says it. The rows are shown for the form's
///  components (one or several), not for the root or a part (<c>splitContainer1.Panel1</c>); a component the base class
///  created shows its field's access and True, read-only (the field is the base class's code).
/// </summary>
public sealed partial class DocumentHost
{
    private const string ModifiersProperty = "Modifiers";

    private const string GenerateMemberProperty = "GenerateMember";

    /// <summary>The root's row that says which language the form is shown in.</summary>
    private const string LanguageProperty = "Language";

    /// <summary>What the Language row calls the default language (the neutral .resx).</summary>
    public const string DefaultLanguage = "(Default)";

    /// <summary>The cultures the runtime knows, by name: offered after the ones the form has a file for.</summary>
    private static readonly Lazy<string[]> s_cultures = new(() =>
    [
        .. System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.AllCultures).Select(c => c.Name).Where(CultureResx.IsName)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
    ]);

    /// <summary>Whether the form is Localizable: its root's values are applied from the .resx (<c>resources.ApplyResources(this, "$this")</c>).</summary>
    private static bool IsLocalizable(DesignerFile file) => LocalizedKey(file, file.Editor.Code.ClassName) is not null;

    /// <summary>Whether the rows of the root apply: the root alone is selected.</summary>
    private static bool IsRootAlone(DesignerFile file, IReadOnlyList<string> ids) => ids is [var only] && only == file.Editor.Code.ClassName;

    /// <summary>The design rows of the root, when it alone is selected: Language, for a Localizable form.</summary>
    private static List<PropertyItem> RootDesignItems(DesignerFile file, IReadOnlyList<string> ids)
    {
        List<PropertyItem> items = [];
        if (!IsRootAlone(file, ids))
        {
            return items;
        }

        bool localizable = IsLocalizable(file);
        // Also while a language is shown, whatever the form is: the row is the way back to (Default).
        if (localizable || file.Language is not null)
        {
            IReadOnlyList<string> existing = file.Languages;
            string shown = file.Language ?? DefaultLanguage;
            items.Add(new PropertyItem(LanguageProperty, LanguageProperty, "Design", typeof(string).FullName!, shown, IsReadOnly: false, IsDefault: file.Language is null, PropertyEditorKind.None)
            {
                Description = "The language the form is shown and edited in. A localizable value set while a language is shown goes to that language's resource file; components are added, deleted and renamed in (Default).",
                // (Default), the cultures the form has a file for, then the others.
                StandardValues = [DefaultLanguage, .. existing, .. s_cultures.Value.Except(existing, StringComparer.OrdinalIgnoreCase)],
                Value = JsonSerializer.SerializeToElement(shown),
            });
        }

        items.Add(new PropertyItem(LocalizableProperty, LocalizableProperty, "Design", typeof(bool).FullName!, localizable ? "True" : "False", IsReadOnly: false, IsDefault: !localizable, PropertyEditorKind.None)
        {
            Description = "Whether the form's localizable values (texts, sizes, locations) are kept in its resource file, one file per language, instead of in the code.",
            StandardValues = ["False", "True"],
            Value = JsonSerializer.SerializeToElement(localizable),
        });
        return items;
    }

    /// <summary>The root's row that says whether the form keeps its localizable values in the .resx.</summary>
    private const string LocalizableProperty = "Localizable";

    /// <summary>
    ///  The Localizable switch, one transaction. True moves the localizable
    ///  values that have a statement, of the root and of each own component, to the neutral .resx and writes their
    ///  <c>resources.ApplyResources</c> calls; False writes the neutral values back as statements and removes the
    ///  calls. False is refused while a culture's file holds values, naming the files: those values would be lost to
    ///  the form.
    /// </summary>
    private TextEdit? LocalizableChange(DesignerFile file, JsonElement? value)
    {
        bool localizable = value?.ValueKind switch
        {
            null or JsonValueKind.Null or JsonValueKind.False => false,
            JsonValueKind.True => true,
            JsonValueKind.String when bool.TryParse(value.Value.GetString(), out bool b) => b,
            _ => throw new RpcException(RpcErrorCodes.InvalidParams, "Localizable is True or False."),
        };
        if (file.Language is not null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Switch Language to (Default) to change Localizable.");
        }

        if (localizable == IsLocalizable(file))
        {
            return null;
        }

        return localizable ? MakeLocalizable(file) : MakeNotLocalizable(file);
    }

    /// <summary>The root and the form's own components (fields and locals of this file, not the base class's), by name.</summary>
    private static List<(string Name, IComponent Component)> OwnComponents(DesignerFile file, LoadedDesign design)
    {
        List<(string, IComponent)> components = [];
        foreach (string name in file.Editor.Code.Fields.Select(f => f.Name).Concat(file.Editor.Code.Locals.Select(l => l.Name).Where(file.Editor.IsLocal)))
        {
            if (design.Find(name) is { } component && component != design.Root && design.InheritanceOf(component) == InheritanceLevel.NotInherited)
            {
                components.Add((name, component));
            }
        }

        components.Add((file.Editor.Code.ClassName, design.Root));
        return components;
    }

    private TextEdit? MakeLocalizable(DesignerFile file)
    {
        (List<(string Component, List<string> Properties)> moved, List<DesignerFile.LocalizedValue> values) = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            string root = file.Editor.Code.ClassName;
            List<(string, List<string>)> list = [];
            List<DesignerFile.LocalizedValue> resx = [];
            foreach ((string name, IComponent component) in OwnComponents(file, design))
            {
                if (!HasLocalizableProperties(component))
                {
                    // A timer, a tool tip: nothing of it is localizable, so nothing applies resources to it.
                    continue;
                }

                PropertyDescriptorCollection properties = TypeDescriptor.GetProperties(component);
                string target = name == root ? "this" : name;
                string key = name == root ? "$this" : name;
                List<string> names = [];
                foreach (DesignerStatement statement in design.Code.Statements.Where(s => s.Kind == StatementKind.Assign && s.Component == target && s.Member is not null && !s.Member.Contains('.', StringComparison.Ordinal)))
                {
                    // The value the statement gives (not the live one: layout may have changed it), when the .resx can
                    // hold it as text and give the same value back, and when the statement is a value written out,
                    // as the designer writes one: an expression that is computed (Application.ProductName, a
                    // concatenation, the project's resources) would be frozen at what it gave on this machine. What the designer keeps instead of applying
                    // (Visible, Enabled, the form's placement: D-037) stays a statement, and so does a value that
                    // is read from the resources already or that the .resx cannot say as text.
                    if (properties[statement.Member!] is not { } property || IsShadowed(design, component, property)
                        || !design.AssignedValues.TryGetValue(statement.Index, out object? assigned) || assigned is null
                        || statement.Value is null || statement.Value.DescendantNodesAndSelf().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax>().Any(n => n.Identifier.Text == "resources")
                        || !IsWrittenValue(statement.Value, assigned)
                        // A table's counts stay with its styles: while those are statements, so are the counts.
                        || (property.Name is "RowCount" or "ColumnCount" && component is System.Windows.Forms.TableLayoutPanel
                            && design.Code.Statements.Any(s => s.Kind == StatementKind.Call && s.Component == target && s.Member is "RowStyles.Add" or "RowStyles.AddRange" or "ColumnStyles.Add" or "ColumnStyles.AddRange"))
                        || ResxValueOf(key, property, assigned) is not { Text: { } text } localized || !ReadsBack(property, text, assigned))
                    {
                        continue;
                    }

                    resx.Add(localized);
                    names.Add(property.Name);
                }

                list.Add((name, names));
            }

            return (list, resx);
        }).GetAwaiter().GetResult();

        string newLine = file.Editor.Code.NewLine;
        return ApplyDesignRow(file, "Set Localizable", editor =>
        {
            foreach ((string component, List<string> properties) in moved)
            {
                editor.SetLocalized(component, properties);
            }
        }, resxChange: text => text ?? ResxMetadata.NewResx(newLine), localizedChange: values);
    }

    /// <summary>
    ///  Whether a statement's value is a value written out: the code the designer itself writes for it, or a literal,
    ///  an object creation of such values, or enum members (with their casts, as Visual Studio writes fonts and
    ///  anchors). Anything else is computed when the form runs, and stays a statement.
    /// </summary>
    private static bool IsWrittenValue(Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax expression, object value)
    {
        try
        {
            if (Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseExpression(CodeValueWriter.Write(value)).IsEquivalentTo(expression, topLevel: false))
            {
                return true;
            }
        }
        catch (NotSupportedException)
        {
            // No code of the designer's for the value: the statement's own shape decides.
        }

        return Written(expression, top: true);

        bool Written(Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax e, bool top) => e switch
        {
            Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax => true,
            Microsoft.CodeAnalysis.CSharp.Syntax.PrefixUnaryExpressionSyntax { Operand: Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax } => true,
            Microsoft.CodeAnalysis.CSharp.Syntax.ParenthesizedExpressionSyntax p => Written(p.Expression, top),
            Microsoft.CodeAnalysis.CSharp.Syntax.CastExpressionSyntax c => Written(c.Expression, top),
            Microsoft.CodeAnalysis.CSharp.Syntax.BinaryExpressionSyntax { OperatorToken.Text: "|" } b => Written(b.Left, top) && Written(b.Right, top),
            Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax { Initializer: null } o => o.ArgumentList is null || o.ArgumentList.Arguments.All(a => Written(a.Expression, top: false)),
            // An enum's member (the value is an enum), or a member of the framework's own types inside a creation
            // (FontStyle.Bold, GraphicsUnit.Point).
            Microsoft.CodeAnalysis.CSharp.Syntax.MemberAccessExpressionSyntax m => top ? value is Enum : m.ToString().StartsWith("System.", StringComparison.Ordinal),
            _ => false,
        };
    }

    /// <summary>Whether a .resx text gives a property its value back, through the property's converter.</summary>
    private static bool ReadsBack(PropertyDescriptor property, string text, object value)
    {
        try
        {
            return value is string || (property.Converter.CanConvertFrom(typeof(string)) && Equals(property.Converter.ConvertFromInvariantString(text), value));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private TextEdit? MakeNotLocalizable(DesignerFile file)
    {
        // The other languages' values would be left without a form to apply them.
        // The names as an XML reader gives them: an element the designer does not edit (a CDATA section) counts too.
        string[] holding = [.. file.Languages.Where(c => ResxData.AllNames(file.CultureText(c)).Any(n => !n.StartsWith(">>", StringComparison.Ordinal))).Select(c => Path.GetFileName(file.CulturePath(c)))];
        if (holding.Length > 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams,
                $"Localizable cannot be set to False while {string.Join(", ", holding)} {(holding.Length == 1 ? "holds" : "hold")} values of {(holding.Length == 1 ? "another language" : "other languages")}: remove {(holding.Length == 1 ? "that file" : "those files")}, or {(holding.Length == 1 ? "its" : "their")} values, first.");
        }

        string? resx = file.ResxText;
        (List<string> localized, List<(string Component, string Property, string Code)> statements, List<string> removed) = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            string root = file.Editor.Code.ClassName;
            List<string> components = [];
            List<(string, string, string)> written = [];
            List<string> gone = [];
            List<string> unwritable = [];
            IReadOnlyList<string> names = ResxData.AllNames(resx);
            HashSet<string> uneditable = [.. ResxData.UneditableNames(resx)];
            string code = file.Editor.Text;
            foreach ((string name, IComponent component) in OwnComponents(file, design).Where(c => file.Editor.IsLocalized(c.Name)))
            {
                components.Add(name);
                PropertyDescriptorCollection properties = TypeDescriptor.GetProperties(component);
                // The key is the call's (a renamed component keeps the one it had).
                string prefix = LocalizedKey(file, name) + ".";
                foreach (string entry in names.Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && !n[prefix.Length..].Contains('.', StringComparison.Ordinal)))
                {
                    if (properties[entry[prefix.Length..]] is not { IsReadOnly: false } property)
                    {
                        // Not a value the call applies, and a statement reads it (an image list's images:
                        // resources.GetObject("imageList1.Images0")): it stays in the .resx, as it is.
                        if (!code.Contains($"\"{entry}\"", StringComparison.Ordinal))
                        {
                            unwritable.Add(entry);
                        }

                        continue;
                    }

                    // An element the designer cannot read (a CDATA section): its value would be lost.
                    if (uneditable.Contains(entry))
                    {
                        unwritable.Add(entry);
                        continue;
                    }

                    // A statement reads this very value (resources.GetString("x.Text"), an image's GetObject): the
                    // entry is the statement's and stays where it is, with the statement.
                    if (file.Editor.AssignsFromResources(name, property.Name))
                    {
                        continue;
                    }

                    // A statement after the call holds a value of its own: it is what the form shows, and it stays;
                    // the entry it hid goes.
                    if (file.Editor.AssignsAfterResources(name, property.Name))
                    {
                        gone.Add(entry);
                        continue;
                    }

                    // A value the .resx holds as bytes (an image) stays there: its statement reads it.
                    if (ResxData.GetRaw(resx, entry) is { } raw && raw.Attributes.Contains("mimetype", StringComparison.Ordinal))
                    {
                        written.Add((name, property.Name, $"(({CodeValueWriter.TypeName(property.PropertyType)})(resources.GetObject(\"{entry}\")))"));
                        continue;
                    }

                    try
                    {
                        string text = ResxData.GetValue(resx, entry)!;
                        object? value = property.PropertyType == typeof(string) ? text : property.Converter.ConvertFromInvariantString(text);
                        written.Add((name, property.Name, CodeValueWriter.Write(value)));
                        gone.Add(entry);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        unwritable.Add(entry);
                    }
                }
            }

            if (unwritable.Count > 0)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams,
                    $"Localizable cannot be set to False: {string.Join(", ", unwritable)} in {Path.GetFileName(file.ResxPath)} cannot be written as code.");
            }

            return (components, written, gone);
        }).GetAwaiter().GetResult();

        return ApplyDesignRow(file, "Set Localizable", editor =>
        {
            // The statements first, while each section still has its call: an emptied section would lose its place.
            foreach ((string component, string property, string code) in statements)
            {
                editor.SetProperty(component, property, code);
            }

            foreach (string component in localized)
            {
                editor.ClearLocalized(component);
            }

            editor.RemoveUnusedResources();
        }, resxChange: text => text is null ? null : removed.Aggregate(text, (r, name) => ResxData.SetValue(r, name, null, null)));
    }

    /// <summary>
    ///  <c>property/set</c> of the root's Language: the document is shown in that culture from now on. Not an
    ///  edit: nothing is written and there is no undo step. The design is loaded again from the culture's files, and
    ///  the owner and its views are told (<c>document/languageChanged</c>), each time, changed or not.
    /// </summary>
    private async ValueTask<object?> SetLanguageAsync(int documentId, JsonElement? value, CancellationToken cancellationToken)
    {
        string? language = value is null or { ValueKind: JsonValueKind.Null } ? null
            : value.Value.ValueKind == JsonValueKind.String ? value.Value.GetString()!.Trim()
            : throw new RpcException(RpcErrorCodes.InvalidParams, "Language is a culture name, or (Default).");
        if (language is "" || string.Equals(language, DefaultLanguage, StringComparison.OrdinalIgnoreCase))
        {
            language = null;
        }

        await _editGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (DesignDocument document, DesignerFile file) = Editable(documentId);
            if (language is not null)
            {
                if (!IsLocalizable(file))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, "The form is not Localizable: it has one language.");
                }

                // The name as the form's file spells it, else as the runtime does (IT-it: it-IT).
                language = file.Languages.FirstOrDefault(l => string.Equals(l, language, StringComparison.OrdinalIgnoreCase)) ?? CultureName(language);
            }

            string? before = file.Language;
            // Also when the language shown is chosen again and its file changed on disk meanwhile.
            bool readAgain = file.SetLanguage(language);
            if (readAgain || !string.Equals(before, file.Language, StringComparison.Ordinal))
            {
                DesignRect bounds = document.RootBounds;
                DesignPoint origin = document.FrameOrigin;
                IReadOnlyList<Diagnostic> diagnostics;
                try
                {
                    diagnostics = await ReloadAsync(document, _project?.Current).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
                {
                    // The culture's file cannot be read: the form stays in the language it was shown in.
                    file.SetLanguage(before);
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"The form cannot be shown in {language ?? DefaultLanguage}: {ex.Message}");
                }

                _logger.LogInformation("Document {DocumentId} is shown in {Language}.", documentId, file.Language ?? DefaultLanguage);
                await _session.NotifyAsync(RpcMethods.DocumentLanguageChanged, new DocumentLanguageChangedParams(documentId, file.Languages) { Language = file.Language }, CancellationToken.None).ConfigureAwait(false);
                await _session.NotifyAsync(RpcMethods.OutlineChanged, new OutlineChangedParams(documentId), CancellationToken.None).ConfigureAwait(false);
                await _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(documentId, diagnostics), CancellationToken.None).ConfigureAwait(false);
                if (document.RootBounds != bounds || document.FrameOrigin != origin)
                {
                    await _session.NotifyAsync(RpcMethods.SurfaceSizeChanged, new SurfaceSizeChangedParams(documentId, document.RootBounds.Width, document.RootBounds.Height) { FrameOrigin = document.FrameOrigin }, CancellationToken.None).ConfigureAwait(false);
                }

                // The glyphs of the design just loaded, and the command states (the structural ones follow the language).
                await KeepSelectionAsync(document, file).ConfigureAwait(false);
                await _session.NotifyAsync(RpcMethods.CommandsChanged, new CommandsChangedParams(documentId, CommandStates(document, file)), CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await _session.NotifyAsync(RpcMethods.DocumentLanguageChanged, new DocumentLanguageChangedParams(documentId, file.Languages) { Language = file.Language }, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            _editGate.Release();
        }

        return null;
    }

    /// <summary>A culture's name as the runtime writes it, or the name given when the runtime does not know it.</summary>
    private static string CultureName(string language)
    {
        if (!CultureResx.IsName(language))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"'{language}' is not a culture name (it, it-IT, pt-BR).");
        }

        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(language).Name is { Length: > 0 } name ? name : language;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return language;
        }
    }

    /// <summary>
    ///  The commands that change the form's structure, which is the default language's: disabled, and
    ///  refused, while another language is shown.
    /// </summary>
    private static bool IsStructural(string commandId)
        => commandId is DeleteCommand or CutCommand or PasteCommand or MoveUpCommand or MoveDownCommand or PromoteCommand or DemoteCommand
            || commandId == s_bringToFront.Id || commandId == s_sendToBack.Id;

    /// <summary>The requests that change the form's structure and name the document: refused before they run while a language is shown.</summary>
    private static readonly HashSet<string> s_structuralMethods =
    [
        RpcMethods.ComponentAdd, RpcMethods.ComponentDelete, RpcMethods.ComponentMove, RpcMethods.ClipboardCut, RpcMethods.ClipboardPaste,
    ];

    /// <summary>Refuses a request that changes the structure of a document shown in a language (this session's, or one it is a view of).</summary>
    private void RefuseStructureInLanguage(string method, int documentId)
    {
        if (s_structuralMethods.Contains(method) && _registry.Find(documentId) is { File.Language: not null }
            && (_registry.Owner(documentId) == _session || _registry.IsAttached(documentId, _session)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, DesignerFile.StructureRefusal);
        }
    }

    /// <summary>The design rows of the selection, in the order the grid lists them; none when a component has none.</summary>
    private static List<PropertyItem> DesignItems(DesignerFile file, IReadOnlyList<string> ids, IComponent[] components)
    {
        if (components.Length == 0)
        {
            return [];
        }

        MemberInfo?[] members = [.. components.Select((c, i) => MemberOf(file, ids[i], c))];
        return members.Any(m => m is null) ? [] : [GenerateMemberItem(members!), ModifiersItem(file, members!)];
    }

    /// <summary>
    ///  What the source says of a component's member: its access, whether this file declares it (else the base class
    ///  does), and whether it is a local of InitializeComponent instead of a field (GenerateMember False).
    /// </summary>
    private sealed record MemberInfo(string Access, bool IsOwn, bool IsLocal = false);

    /// <summary>The member of a component: its field in this file, or the base class's field for an inherited one; null for the root, a part, or a component without a field.</summary>
    private static MemberInfo? MemberOf(DesignerFile file, string id, IComponent component)
    {
        LoadedDesign design = file.Design!;
        if (component == design.Root || id.Contains('.', StringComparison.Ordinal) || DesignGeometry.IsPart(design, component))
        {
            return null;
        }

        if (file.Editor.Code.Fields.FirstOrDefault(f => f.Name == id) is { } field)
        {
            return new MemberInfo(field.Modifiers, IsOwn: true);
        }

        // A local that names the component (not one that hides a base class's field).
        if (file.Editor.IsLocal(id))
        {
            return new MemberInfo(FieldAccess.Private, IsOwn: true, IsLocal: true);
        }

        if (design.InheritanceOf(component) == InheritanceLevel.NotInherited)
        {
            return null;
        }

        for (Type? type = design.RootType; type is not null; type = type.BaseType)
        {
            if (type.GetField(id, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { } inherited
                && ReferenceEquals(inherited.GetValue(design.Root), component))
            {
                return new MemberInfo(AccessOf(inherited), IsOwn: false);
            }

            // A VB base's WithEvents field: a property over a private field, as accessible as the property.
            if (type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Select(f => (Field: f, Property: Serialization.DesignerLoader.WithEventsProperty(f)))
                    .FirstOrDefault(p => p.Property is { GetMethod: not null } && string.Equals(p.Property.Name, id, StringComparison.OrdinalIgnoreCase)) is { Property.GetMethod: { } getter } withEvents
                && ReferenceEquals(withEvents.Field.GetValue(design.Root), component))
            {
                return new MemberInfo(getter switch
                {
                    { IsPublic: true } => "public",
                    { IsFamily: true } => "protected",
                    { IsAssembly: true } => "internal",
                    { IsFamilyOrAssembly: true } => "protected internal",
                    { IsFamilyAndAssembly: true } => "private protected",
                    _ => FieldAccess.Private,
                }, IsOwn: false);
            }
        }

        return null;
    }

    private static string AccessOf(FieldInfo field) => field switch
    {
        { IsPublic: true } => "public",
        { IsFamily: true } => "protected",
        { IsAssembly: true } => "internal",
        { IsFamilyOrAssembly: true } => "protected internal",
        { IsFamilyAndAssembly: true } => "private protected",
        _ => FieldAccess.Private,
    };

    /// <summary>The grid's GenerateMember item: True for a field, False for a local of InitializeComponent.</summary>
    private static PropertyItem GenerateMemberItem(MemberInfo[] members)
    {
        bool[] values = [.. members.Select(m => !m.IsLocal)];
        bool mixed = values.Distinct().Count() > 1;
        return new PropertyItem(GenerateMemberProperty, GenerateMemberProperty, "Design", typeof(bool).FullName!, mixed ? "" : values[0] ? "True" : "False",
            IsReadOnly: members.Any(m => !m.IsOwn), IsDefault: values.All(v => v), PropertyEditorKind.None)
        {
            Description = "Whether the component has a field in the class; False declares it as a local of InitializeComponent.",
            StandardValues = ["False", "True"],
            Value = mixed ? null : JsonSerializer.SerializeToElement(values[0]),
            IsMixed = mixed,
        };
    }

    /// <summary>The grid's Modifiers item: read-only for a local (it has no access) and for an inherited component.</summary>
    private static PropertyItem ModifiersItem(DesignerFile file, MemberInfo[] members)
    {
        string[] values = [.. members.Select(m => m.Access)];
        bool mixed = values.Distinct(StringComparer.Ordinal).Count() > 1;

        // "private protected" is offered when the file has it (the plan: the common five otherwise).
        bool hasPrivateProtected = values.Contains("private protected") || file.Editor.Code.Fields.Any(f => f.Modifiers == "private protected");
        return new PropertyItem(ModifiersProperty, ModifiersProperty, "Design", typeof(string).FullName!, mixed ? "" : values[0],
            IsReadOnly: members.Any(m => !m.IsOwn || m.IsLocal), IsDefault: values.All(v => v == FieldAccess.Private), PropertyEditorKind.None)
        {
            Description = "The access of the component's field in code.",
            StandardValues = [.. FieldAccess.All.Where(a => a != "private protected" || hasPrivateProtected)],
            Value = mixed ? null : JsonSerializer.SerializeToElement(values[0]),
            IsMixed = mixed,
        };
    }

    /// <summary>Sets the access of the components' fields (null: back to private), one transaction.</summary>
    private static TextEdit? ModifiersChange(DesignerFile file, IReadOnlyList<string> ids, JsonElement? value)
    {
        string access = value is null ? FieldAccess.Private
            : value.Value.ValueKind == JsonValueKind.String && FieldAccess.Normalize(value.Value.GetString()) is { } normalized ? normalized
            : throw new RpcException(RpcErrorCodes.InvalidParams, $"Modifiers is one of: {string.Join(", ", FieldAccess.All)}.");
        RefuseWithoutMember(file, ids, ModifiersProperty, "given another access");
        if (ids.FirstOrDefault(file.Editor.IsLocal) is { } local)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{local} is a local of InitializeComponent (GenerateMember is False): it has no access to set.");
        }

        return ApplyDesignRow(file, "Set Modifiers", editor =>
        {
            foreach (string id in ids)
            {
                editor.SetFieldModifiers(id, access);
            }
        });
    }

    /// <summary>
    ///  Gives the components a field (true) or makes them locals of InitializeComponent (false), one transaction. A field
    ///  the form's code uses stays a field: the request is refused with the lines of the uses, and nothing changes.
    /// </summary>
    private static TextEdit? GenerateMemberChange(DesignerFile file, IReadOnlyList<string> ids, JsonElement? value)
    {
        bool generate = value?.ValueKind switch
        {
            null or JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.Value.GetString(), out bool b) => b,
            _ => throw new RpcException(RpcErrorCodes.InvalidParams, "GenerateMember is True or False."),
        };
        RefuseWithoutMember(file, ids, GenerateMemberProperty, "made a local or a field");
        string className = file.Editor.Code.ClassName;
        if (!generate)
        {
            // The code-behind as the designer has it, then the other files of the class in the project.
            string scope = file.Scope();
            List<(string Name, string Text, bool Part)> sources = file.CodeText is { } codeBehind ? [(Path.GetFileName(file.CodePath)!, codeBehind, false)] : [];
            sources.AddRange(file.ClassParts().Select(p => (p.Name, p.Text, true)));
            foreach (string id in ids.Where(id => !file.Editor.IsLocal(id)))
            {
                foreach ((string name, string text, bool part) in sources)
                {
                    if ((part ? file.PartFieldUses(text, scope, id) : file.FieldUses(text, id)) is { Count: > 0 } lines)
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams,
                            $"{id} is used by the form's code ({name} line {string.Join(", ", lines)}): it stays a field (GenerateMember True).");
                    }
                }
            }
        }

        return ApplyDesignRow(file, "Set GenerateMember", editor =>
        {
            foreach (string id in ids)
            {
                editor.SetGenerateMember(id, generate);
            }
        });
    }

    /// <summary>
    ///  Whether the design rows apply to the components: each has a field or a local in this file, or a field of the base
    ///  class. Only then are <c>Modifiers</c> and <c>GenerateMember</c> the designer's names; otherwise they are the
    ///  component's own properties, if it has them.
    /// </summary>
    private Task<bool> HasDesignRowsAsync(DesignerFile file, IReadOnlyList<string> ids) => _ui.InvokeAsync(()
        => ids.Count > 0 && file.Design is { } design && ids.All(id => design.Find(id) is { } component && MemberOf(file, id, component) is not null));

    /// <summary>One transaction of the source writer; what it refuses (the reason is its message) is the request's refusal.</summary>
    private static TextEdit? ApplyDesignRow(DesignerFile file, string label, Action<DesignerCodeEditor> change, Func<string, string>? codeChange = null,
        Func<string?, string?>? resxChange = null, IReadOnlyList<DesignerFile.LocalizedValue>? localizedChange = null)
    {
        try
        {
            return file.Apply(label, change, codeChange, resxChange, localizedChange: localizedChange);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
        }
    }

    /// <summary>Refuses a design row's change for the root, a part, an inherited component, or a component that has no field in this file.</summary>
    private static void RefuseWithoutMember(DesignerFile file, IReadOnlyList<string> ids, string property, string action)
    {
        if (ids.Count == 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "No component to change.");
        }

        RefuseInherited(file, ids, action);
        foreach (string id in ids)
        {
            if (file.Design?.Find(id) is not { } component)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"No component named {id}.");
            }

            if (MemberOf(file, id, component) is null)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} has no field in the designer file: {property} does not apply to it.");
            }
        }
    }
}
