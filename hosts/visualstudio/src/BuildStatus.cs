// The designer server's build as Visual Studio shows it: the designer's page has no status line, and says
// where a build of the project is through the bridge's buildProgress ("Building the project… 12 s", and whether the
// page can cancel it). Every designer of a project hears the same build, so one line is shown: a designer's that can
// be cancelled first, else the one told last. No Visual Studio here: the tests read it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace WinFormsNT.Designer.VisualStudio
{
    /// <summary>A designer's progress line.</summary>
    internal sealed class BuildLine
    {
        public BuildLine(string text, bool cancellable)
        {
            Text = text;
            Cancellable = cancellable;
        }

        public string Text { get; }

        public bool Cancellable { get; }
    }

    /// <summary>
    ///  Each open designer's progress line and the one that is shown. <typeparamref name="TKey"/> is the designer;
    ///  <c>changed</c> runs after each call that changed what is shown (null: no build runs).
    /// </summary>
    internal sealed class BuildStatus<TKey>
        where TKey : class
    {
        /// <summary>In the order told: a line told again goes to the end.</summary>
        private readonly List<KeyValuePair<TKey, BuildLine>> _lines = new List<KeyValuePair<TKey, BuildLine>>();
        private readonly Action<BuildLine?> _changed;

        public BuildStatus(Action<BuildLine?>? changed = null) => _changed = changed ?? (_ => { });

        /// <summary>What is shown now.</summary>
        public BuildLine? Line
        {
            get
            {
                BuildLine? shown = null;
                foreach (KeyValuePair<TKey, BuildLine> entry in _lines)
                {
                    if (shown == null || entry.Value.Cancellable || !shown.Cancellable)
                    {
                        shown = entry.Value;
                    }
                }

                return shown;
            }
        }

        /// <summary>The designers whose page can cancel its build: the ones Cancel is sent to.</summary>
        public IReadOnlyList<TKey> Cancellable => _lines.Where(l => l.Value.Cancellable).Select(l => l.Key).ToList();

        /// <summary>A designer's page told its line (a null text: no build runs, or the page is gone).</summary>
        public void Set(TKey designer, string? text, bool cancellable)
        {
            BuildLine? before = Line;
            _lines.RemoveAll(l => ReferenceEquals(l.Key, designer));
            if (text != null)
            {
                _lines.Add(new KeyValuePair<TKey, BuildLine>(designer, new BuildLine(text, cancellable)));
            }

            BuildLine? after = Line;
            if (before?.Text != after?.Text || before?.Cancellable != after?.Cancellable)
            {
                _changed(after);
            }
        }
    }
}
