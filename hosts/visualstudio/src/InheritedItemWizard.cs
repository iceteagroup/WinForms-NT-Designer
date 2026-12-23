// The wizard of the Inherited Form and Inherited User Control item templates (vsix/ItemTemplates): Visual Studio runs it
// while Add New Item creates the files. The project's designer server finds the base classes and shows its Inheritance
// Picker, modal over Visual Studio; the class chosen there is the template's $baseclass$. Cancel creates nothing.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TemplateWizard;
using Task = System.Threading.Tasks.Task;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>Named by the .vstemplate files (WizardExtension), so public with a public constructor.</summary>
    public sealed class InheritedItemWizard : IWizard
    {
        /// <summary>The template's own parameter: form or userControl.</summary>
        private const string KindParameter = "$baseclasskind$";

        /// <summary>The parameter the template's files inherit from.</summary>
        private const string BaseClassParameter = "$baseclass$";

        public void RunStarted(object automationObject, Dictionary<string, string> replacementsDictionary, WizardRunKind runKind, object[] customParams)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? chosen;
            try
            {
                string project = ProjectOf(automationObject) ?? throw new InvalidOperationException("The project the item is added to was not found.");
                if (!Messages.IsWinFormsNTProject(project))
                {
                    throw new InvalidOperationException($"{System.IO.Path.GetFileName(project)} is not a WinForms NT project.");
                }

                replacementsDictionary.TryGetValue("$safeitemname$", out string? name);
                chosen = Choose(Package(), project, replacementsDictionary[KindParameter], name ?? "");
            }
            catch (OperationCanceledException)
            {
                // Cancelled while the project was built.
                chosen = null;
            }
            catch (Exception e)
            {
                DesignerPackage.Instance?.Log($"The base class could not be chosen: {e}");
                VsShellUtilities.ShowMessageBox(ServiceProvider.GlobalProvider, $"The base class could not be chosen: {e.GetBaseException().Message}", "WinForms NT Designer",
                    OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                chosen = null;
            }

            // Visual Studio's word for "add nothing, and say nothing".
            replacementsDictionary[BaseClassParameter] = chosen ?? throw new WizardCancelledException();
        }

        public bool ShouldAddProjectItem(string filePath) => true;

        public void BeforeOpeningFile(EnvDTE.ProjectItem projectItem)
        {
        }

        public void ProjectFinishedGenerating(EnvDTE.Project project)
        {
        }

        public void ProjectItemFinishedGenerating(EnvDTE.ProjectItem projectItem)
        {
        }

        public void RunFinished()
        {
        }

        /// <summary>The project selected in Solution Explorer, which Add New Item adds to.</summary>
        private static string? ProjectOf(object automationObject)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return automationObject is EnvDTE.DTE dte && dte.ActiveSolutionProjects is Array projects && projects.Length > 0
                && projects.GetValue(0) is EnvDTE.Project project && !string.IsNullOrEmpty(project.FullName) ? project.FullName : null;
        }

        /// <summary>The designer's package, loaded now when Visual Studio has not yet (it loads in the background).</summary>
        private static DesignerPackage Package()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (DesignerPackage.Instance?.Servers == null && ServiceProvider.GlobalProvider.GetService(typeof(SVsShell)) is IVsShell shell)
            {
                Guid package = new Guid(Guids.Package);
                ErrorHandler.ThrowOnFailure(shell.LoadPackage(ref package, out _));
            }

            return DesignerPackage.Instance is DesignerPackage loaded && loaded.Servers != null ? loaded : throw new InvalidOperationException("The WinForms NT Designer extension did not load.");
        }

        private static string? Choose(DesignerPackage package, string project, string kind, string name)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartOptions options = package.StartOptionsOf(project);
            RunningServer? server = null;
            // The server's start and the project's build, under Visual Studio's wait dialog, which can cancel them.
            ThreadHelper.JoinableTaskFactory.Run("WinForms NT Designer", async (progress, cancellationToken) =>
            {
                progress.Report(new ThreadedWaitDialogProgressData($"Finding the classes {name} can inherit from...", isCancelable: true));
                System.Threading.Tasks.Task<RunningServer> starting = Task.Run(() => package.Servers.GetAsync(project, options));
                if (await Task.WhenAny(starting, Task.Delay(Timeout.Infinite, cancellationToken)) != starting)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                server = await starting;
                await BaseClassClient.PrepareAsync(server.Port, server.Token, kind, cancellationToken);
            }, TimeSpan.FromMilliseconds(500));

            // The picker is another process's window that Visual Studio's owns: this thread must go on with its messages while
            // it is open (a thread that waits would hang both). Visual Studio takes no input meanwhile (NativeDialogOwner).
#pragma warning disable VSTHRD001, VSTHRD002 // The pumped frame is what keeps this from a deadlock, and the task is over after it.
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            DispatcherFrame open = new DispatcherFrame();
            string theme = WebViews.Theme();
            System.Threading.Tasks.Task<string?> picking = Task.Run(() => BaseClassClient.PickAsync(server!.Port, server.Token, kind, name, theme,
                handle => dispatcher.BeginInvoke(new Action(() => NativeDialogOwner.Own(handle, package.Log))), CancellationToken.None));
            _ = picking.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => open.Continue = false)), CancellationToken.None,
                System.Threading.Tasks.TaskContinuationOptions.None, System.Threading.Tasks.TaskScheduler.Default);
            Dispatcher.PushFrame(open);
            return picking.GetAwaiter().GetResult();
#pragma warning restore VSTHRD001, VSTHRD002
        }
    }
}
