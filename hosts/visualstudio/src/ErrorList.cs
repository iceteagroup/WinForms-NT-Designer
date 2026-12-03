// The designers' problems in Visual Studio's Error List: one provider owned by the
// package, one list of entries per designer (ProblemTable says what changes), a double click opens the file at the line.
// All of it on the UI thread.
using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class DesignerErrorList : IDisposable
    {
        private readonly DesignerPackage _package;
        private readonly ProblemTable _table = new ProblemTable();
        private readonly Dictionary<string, Dictionary<Problem, ErrorTask>> _tasks = new Dictionary<string, Dictionary<Problem, ErrorTask>>(StringComparer.OrdinalIgnoreCase);
        private ErrorListProvider? _provider;

        public DesignerErrorList(DesignerPackage package) => _package = package;

        /// <summary>The designer's problems are now these (each message of its page replaces the ones before).</summary>
        public void Replace(DesignerPane pane, IReadOnlyList<Problem> problems)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Apply(pane, _table.Replace(pane.File, problems));
        }

        /// <summary>The designer closed, or its page is gone with its server: its entries go.</summary>
        public void Remove(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Apply(pane, _table.Remove(pane.File));
        }

        /// <summary>
        ///  Makes the Error List's entries of the designer those of the table. One entry that Visual Studio does not
        ///  take or give back does not stop the others, and what this class remembers stays what the list has: an
        ///  entry is remembered once it is in the list, and forgotten before it is taken out.
        /// </summary>
        private void Apply(DesignerPane pane, ProblemChange change)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (change.IsEmpty)
            {
                return;
            }

            ErrorListProvider provider;
            IVsHierarchy? hierarchy;
            try
            {
                provider = _provider ??= new ErrorListProvider(_package) { ProviderName = "WinForms NT Designer", ProviderGuid = new Guid(Guids.ErrorList) };
                hierarchy = change.Added.Count > 0 && pane.Project is string project ? _package.ProjectHierarchy(project) : null;
            }
            catch (Exception e)
            {
                _package.Log($"The Error List could not be reached: {e.Message}");
                return;
            }

            if (!_tasks.TryGetValue(pane.File, out Dictionary<Problem, ErrorTask>? tasks))
            {
                _tasks[pane.File] = tasks = new Dictionary<Problem, ErrorTask>();
            }

            int failed = 0;
            string? failure = null;
            Quietly(provider.SuspendRefresh);
            try
            {
                foreach (Problem problem in change.Removed)
                {
                    if (tasks.TryGetValue(problem, out ErrorTask? task))
                    {
                        tasks.Remove(problem);
                        try
                        {
                            provider.Tasks.Remove(task);
                        }
                        catch (Exception e)
                        {
                            failed++;
                            failure = e.Message;
                        }
                    }
                }

                foreach (Problem problem in change.Added)
                {
                    if (tasks.ContainsKey(problem))
                    {
                        continue;
                    }

                    try
                    {
                        ErrorTask task = new ErrorTask
                        {
                            Category = TaskCategory.Misc,
                            ErrorCategory = problem.Severity switch
                            {
                                ProblemSeverity.Error => TaskErrorCategory.Error,
                                ProblemSeverity.Warning => TaskErrorCategory.Warning,
                                _ => TaskErrorCategory.Message,
                            },
                            Text = problem.Text,
                            Document = problem.File,
                            // The Error List's lines and columns count from 0.
                            Line = problem.Line is int line ? line - 1 : -1,
                            Column = problem.Column is int column ? column - 1 : -1,
                            HierarchyItem = hierarchy,
                        };
                        task.Navigate += (_, _) => Open(pane, problem);
                        provider.Tasks.Add(task);
                        tasks[problem] = task;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        failure = e.Message;
                    }
                }
            }
            finally
            {
                Quietly(provider.ResumeRefresh);
                if (tasks.Count == 0)
                {
                    _tasks.Remove(pane.File);
                }
            }

            if (failed > 0)
            {
                _package.Log($"The Error List could not be updated for {failed} of the designer's problems: {failure}");
            }
        }

        private static void Quietly(Action step)
        {
            try
            {
                step();
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        ///  A double click on an entry: the file in the code editor, at the line and column. Only a file in the
        ///  project's folder is opened (the rule for every file the page names); for another one the output pane says so.
        /// </summary>
        private void Open(DesignerPane pane, Problem problem)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (!pane.OpenFile(problem.File, problem.Line, problem.Column))
                {
                    _package.Log($"{problem.File} was not opened from the Error List: it is not in the folder of the form's project.");
                }
            }
            catch (Exception e)
            {
                _package.Log($"{problem.File} could not be opened: {e.Message}");
            }
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _tasks.Clear();
            _provider?.Tasks.Clear();
            _provider?.Dispose();
            _provider = null;
        }
    }
}
