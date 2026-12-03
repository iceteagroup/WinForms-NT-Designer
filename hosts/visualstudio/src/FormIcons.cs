// The icon of winforms-nt forms in Solution Explorer: a project-tree properties provider of the
// project system (a MEF part) gives a form's .cs its kind's image with the NT badge (FormImages). It applies to the
// projects with the capability WinFormsNT (the winforms-nt package adds it); FormIconsByFiles covers packages from
// before it with the file checks. stock Windows Forms projects (WindowsForms) are left alone.
// The project system passes an item's include (relative to the project) and its own metadata, not the well-known
// metadata such as FullPath: the path is the project's folder and the include. The kind is the item's SubType (Form,
// UserControl, Component) when the project system has set it, else the class's base in the source.
// An item in a folder may be named by its file name alone (the tree's node, not the include): when the project's folder
// and that name are no file, the file of that name is looked for in the project's folders (FilesNamed).
// The project's own node gets the C# project image with the NT badge.
using System;
using System.Collections.Concurrent;
using System.ComponentModel.Composition;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.ProjectSystem;

namespace WinFormsNT.Designer.VisualStudio
{
    [Export(typeof(IProjectTreePropertiesProvider))]
    [AppliesTo("(CSharp | VB) & WinFormsNT & !WindowsForms")]
    [Order(10000)]
    public sealed class FormIcons : IProjectTreePropertiesProvider
    {
        private readonly UnconfiguredProject _project;

        [ImportingConstructor]
        public FormIcons(UnconfiguredProject project) => _project = project;

        public void CalculatePropertyValues(IProjectTreeCustomizablePropertyContext propertyContext, IProjectTreeCustomizablePropertyValues propertyValues)
            => FormIconsByFiles.Set(_project, propertyContext, propertyValues, path => Messages.IsDesignable(path) && File.Exists(Messages.CodeFile(path)));
    }

    [Export(typeof(IProjectTreePropertiesProvider))]
    [AppliesTo("(CSharp | VB) & !WinFormsNT & !WindowsForms")]
    [Order(10000)]
    public sealed class FormIconsByFiles : IProjectTreePropertiesProvider
    {
        private static readonly ConcurrentDictionary<string, bool> s_reported = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly UnconfiguredProject _project;

        [ImportingConstructor]
        public FormIconsByFiles(UnconfiguredProject project) => _project = project;

        public void CalculatePropertyValues(IProjectTreeCustomizablePropertyContext propertyContext, IProjectTreeCustomizablePropertyValues propertyValues)
            => Set(_project, propertyContext, propertyValues, Messages.IsWinFormsNTForm, Messages.IsWinFormsNTProject);

        // The .cs files of a project's folder tree by file name (bin and obj left out), kept for a few seconds: the
        // provider is asked for every item of the tree at once.
        private static readonly ConcurrentDictionary<string, (DateTime Read, ILookup<string, string> Files)> s_files = new ConcurrentDictionary<string, (DateTime, ILookup<string, string>)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The files of that name in the project's folder and its folders, bin and obj left out.</summary>
        internal static IEnumerable<string> FilesNamed(string projectFolder, string name)
        {
            if (!s_files.TryGetValue(projectFolder, out var cached) || DateTime.UtcNow - cached.Read > TimeSpan.FromSeconds(10))
            {
                cached = (DateTime.UtcNow, SourceFiles(projectFolder).ToLookup(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase));
                s_files[projectFolder] = cached;
            }

            return cached.Files[name];
        }

        private static IEnumerable<string> SourceFiles(string folder)
        {
            string[] files, folders;
            try
            {
                files = Directory.GetFiles(folder, "*.cs").Concat(Directory.GetFiles(folder, "*.vb")).ToArray();
                folders = Directory.GetDirectories(folder);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                yield break;
            }

            foreach (string file in files)
            {
                yield return file;
            }

            foreach (string sub in folders)
            {
                string leaf = Path.GetFileName(sub);
                if (leaf.Equals("bin", StringComparison.OrdinalIgnoreCase) || leaf.Equals("obj", StringComparison.OrdinalIgnoreCase) || leaf.StartsWith(".", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (string file in SourceFiles(sub))
                {
                    yield return file;
                }
            }
        }

        internal static void Set(UnconfiguredProject project, IProjectTreeCustomizablePropertyContext propertyContext, IProjectTreeCustomizablePropertyValues propertyValues, Func<string, bool> isForm, Func<string, bool>? isProject = null)
        {
            try
            {
                // The project's node: a winforms-nt project shows the NT badge on Visual Studio's C# project image.
                if (propertyValues.Flags.Contains(ProjectTreeFlags.Common.ProjectRoot))
                {
                    if (isProject == null || isProject(project.FullPath))
                    {
                        ImageMoniker projectImage = FormImages.ProjectOf(project.FullPath);
                        propertyValues.Icon = projectImage.ToProjectSystemType();
                        propertyValues.ExpandedIcon = projectImage.ToProjectSystemType();
                    }

                    return;
                }

                string? name = propertyContext.ItemName;
                if (propertyContext.IsFolder || name == null || !Messages.IsSourceFile(name) || Messages.IsDesignerPart(name))
                {
                    return;
                }

                string? path = null;
                if (propertyContext.Metadata != null && propertyContext.Metadata.TryGetValue("FullPath", out string? full) && !string.IsNullOrEmpty(full))
                {
                    path = full;
                }
                else if (Path.GetDirectoryName(project.FullPath) is string folder)
                {
                    path = Path.GetFullPath(Path.Combine(folder, name));
                    // A file in a folder named by its file name alone: the form of that name in the project's folders.
                    if (!File.Exists(path) && name.IndexOfAny(new[] { '\\', '/' }) < 0)
                    {
                        path = FilesNamed(folder, name).FirstOrDefault(isForm) ?? path;
                    }
                }

                if (path == null || !isForm(path))
                {
                    return;
                }

                string? subType = null;
                propertyContext.Metadata?.TryGetValue("SubType", out subType);
                DesignKind kind = subType switch
                {
                    "Form" => DesignKind.Form,
                    "UserControl" => DesignKind.UserControl,
                    "Component" => DesignKind.Component,
                    _ => Messages.Kind(path),
                };
                // Solution Explorer may draw a form before the package has made the badged images (a solution opened at
                // once, before the package's startup): they are made here then, on the UI thread, once. Without this the
                // form kept the plain image, as the project system does not ask again for an unchanged item.
                if (!FormImages.Ready)
                {
                    Microsoft.VisualStudio.Shell.ThreadHelper.JoinableTaskFactory.Run(async () =>
                    {
                        await Microsoft.VisualStudio.Shell.ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                        FormImages.Initialize(Microsoft.VisualStudio.Shell.ServiceProvider.GlobalProvider, line => DesignerPackage.Instance?.Log(line));
                    });
                }

                PackageGuard.Check();
                ImageMoniker image = FormImages.For(kind);
                propertyValues.Icon = image.ToProjectSystemType();
                propertyValues.ExpandedIcon = image.ToProjectSystemType();
                if (s_reported.TryAdd(project.FullPath, true))
                {
                    DesignerPackage.Instance?.Log($"Solution Explorer: forms of {Path.GetFileName(project.FullPath)} get the NT badge (first: {Path.GetFileName(path)}, {kind}{(FormImages.Ready ? "" : ", plain image: the badged images are not made yet")}).");
                }
            }
            catch (Exception e)
            {
                DesignerPackage.Instance?.Log("Solution Explorer icon: " + e.Message);
            }
        }
    }
}
