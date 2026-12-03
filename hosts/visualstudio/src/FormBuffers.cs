// The text bridge between a designer and Visual Studio's documents (Phase 12): each file the designer changes is
// kept open in an invisible editor, its edits are applied to the text buffer as one ITextEdit (one undo unit, the
// document's dirty state and save), and any other change of those buffers goes back to the designer as a reload.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.TextManager.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class FormBuffer : IDisposable
    {
        private readonly Action<string> _post;
        private readonly DispatcherTimer _reload;
        private IVsInvisibleEditor? _editor;
        private ITextBuffer? _buffer;
        // The document's text lines while Visual Studio has not loaded them yet, and what finds their buffer.
        private IVsTextLines? _lines;
        private IVsEditorAdaptersFactoryService? _adapters;
        private int _applying;

        private FormBuffer(string path, IVsInvisibleEditor? editor, IVsTextLines? lines, IVsEditorAdaptersFactoryService? adapters, Action<string> post)
        {
            Path = path;
            _editor = editor;
            _lines = lines;
            _adapters = adapters;
            _post = post;
            // Typing in the code editor sends one reload per pause, not one per key.
            _reload = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _reload.Tick += (_, _) =>
            {
                _reload.Stop();
                SendReload();
            };
            FindBuffer();
        }

        public string Path { get; }

        /// <summary>
        ///  The file's text buffer in Visual Studio; null when it has none (a .resx open in the resource editor). The
        ///  designer's own file has one only once Visual Studio has loaded it: until then it is looked for again.
        /// </summary>
        public ITextBuffer? Buffer => _buffer ?? FindBuffer();

        /// <summary>
        ///  The text buffer of the document, once Visual Studio has loaded it. The designer opens its form's file
        ///  itself: the document is in the running document table, with no text yet, when the designer starts and opens
        ///  the form's files, and is loaded right after. Before, its buffer was looked for then only, and the designer's
        ///  changes of that file (event handlers) were written to the file on disk behind its editor.
        /// </summary>
        public ITextBuffer? FindBuffer()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_buffer == null && _lines != null && _adapters != null)
            {
                _buffer = _adapters.GetDocumentBuffer(_lines);
                if (_buffer != null)
                {
                    _lines = null;
                    _adapters = null;
                    _buffer.Changed += OnChanged;
                }
            }

            return _buffer;
        }

        /// <summary>Opens the file's buffer in an invisible editor (it stays in the running document table while held).</summary>
        public static FormBuffer Open(string path, Action<string> post)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!File.Exists(path))
            {
                return new FormBuffer(path, null, null, null, post);
            }

            IVsInvisibleEditorManager manager = (IVsInvisibleEditorManager)Package.GetGlobalService(typeof(SVsInvisibleEditorManager));
            IComponentModel model = (IComponentModel)Package.GetGlobalService(typeof(SComponentModel));
            IVsEditorAdaptersFactoryService adapters = model.GetService<IVsEditorAdaptersFactoryService>();
            if (ErrorHandler.Failed(manager.RegisterInvisibleEditor(path, null, (uint)_EDITORREGFLAGS.RIEF_ENABLECACHING, null, out IVsInvisibleEditor editor)))
            {
                return new FormBuffer(path, null, null, null, post);
            }

            Guid iid = typeof(IVsTextLines).GUID;
            if (ErrorHandler.Failed(editor.GetDocData(0, ref iid, out IntPtr data)) || data == IntPtr.Zero)
            {
                return new FormBuffer(path, editor, null, null, post);
            }

            try
            {
                // Its buffer now, or once the document is loaded.
                return new FormBuffer(path, editor, Marshal.GetObjectForIUnknown(data) as IVsTextLines, adapters, post);
            }
            finally
            {
                Marshal.Release(data);
            }
        }

        /// <summary>The file's text as Visual Studio has it (the buffer, else the file on disk).</summary>
        public string Text => Buffer?.CurrentSnapshot.GetText() ?? (File.Exists(Path) ? File.ReadAllText(Path) : "");

        /// <summary>
        ///  Applies a designer change without sending it back: one edit of the buffer (or the file, without one).
        ///  Returns null when it is applied, else why it is not (the result of the
        ///  buffer's edit was not looked at before): the text is then as it was, and the caller rolls the designer back.
        /// </summary>
        public string? Apply(IReadOnlyList<TextEdit> edits)
        {
            if (Buffer == null)
            {
                try
                {
                    string after = Messages.Apply(Text, edits);
                    if (Messages.RemovesFile(Path, after))
                    {
                        // The undo of the change that created the file: it goes, as the designer's own save removes it.
                        File.Delete(Path);
                    }
                    else
                    {
                        File.WriteAllText(Path, after);
                    }

                    return null;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    return $"the file could not be written ({e.Message})";
                }
                catch (ArgumentOutOfRangeException)
                {
                    return "the change does not fit the file's text";
                }
            }

            _applying++;
            try
            {
                using (ITextEdit edit = Buffer.CreateEdit())
                {
                    bool taken;
                    if (edits.Count == 1)
                    {
                        taken = edit.Replace(Span.FromBounds(edits[0].Start, edits[0].End), edits[0].NewText);
                    }
                    else
                    {
                        // Each edit's offsets are in the text the previous one left: one replacement of the result.
                        string text = edit.Snapshot.GetText();
                        taken = edit.Replace(new Span(0, text.Length), Messages.Apply(text, edits));
                    }

                    if (!taken)
                    {
                        // A read-only region of the buffer.
                        edit.Cancel();
                        return "the text is read-only in the editor";
                    }

                    edit.Apply();
                    // Cancelled by the buffer (a read-only document, a check-out refused when the buffer asked): the
                    // snapshot is the one of before.
                    return edit.Canceled ? "the editor did not take the edit (the document is read-only)" : null;
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                // The designer's text and the buffer's differ: the reload that follows makes them equal.
                return "the change does not fit the editor's text";
            }
            catch (InvalidOperationException e)
            {
                // Another edit of the buffer is in progress.
                return $"the editor could not be edited now ({e.Message})";
            }
            finally
            {
                _applying--;
            }
        }

        /// <summary>
        ///  The text the designer and Visual Studio last agreed on: the text sent to the designer, or the
        ///  buffer's after a designer change was applied (<see cref="Agree"/>); null before either.
        /// </summary>
        public string? Synced { get; private set; }

        /// <summary>A designer change was applied: the designer has the text Visual Studio has now.</summary>
        public void Agree() => Synced = Text;

        /// <summary>Sends the buffer's text to the designer now.</summary>
        public void SendReload()
        {
            string text = Text;
            Synced = text;
            _post(Messages.Reload(Path, text));
        }

        private void OnChanged(object? sender, TextContentChangedEventArgs e)
        {
            if (_applying == 0)
            {
                _reload.Stop();
                _reload.Start();
            }
        }

        public void Dispose()
        {
            _reload.Stop();
            _lines = null;
            _adapters = null;
            if (_buffer != null)
            {
                _buffer.Changed -= OnChanged;
            }

            if (_editor != null)
            {
                Marshal.FinalReleaseComObject(_editor);
                _editor = null;
            }
        }
    }
}
