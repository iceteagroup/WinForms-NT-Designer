// The info bars of a designer's window: what the designer has to say
// that is not a problem of a line of code (a change that was not applied, a project that did not build). One bar per
// key; all of it on the UI thread.
using System;
using System.Collections.Generic;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class DesignerInfoBars
    {
        private sealed class Bar : IVsInfoBarUIEvents
        {
            private readonly DesignerInfoBars _owner;
            private readonly Action? _onAction;
            private uint _cookie;

            public Bar(DesignerInfoBars owner, string key, string text, IVsInfoBarUIElement element, Action? onAction)
            {
                _owner = owner;
                Key = key;
                Text = text;
                Element = element;
                _onAction = onAction;
                element.Advise(this, out _cookie);
            }

            public string Key { get; }

            public string Text { get; }

            public IVsInfoBarUIElement Element { get; }

            /// <summary>The host closes it (not the user).</summary>
            public bool Removing { get; set; }

            void IVsInfoBarUIEvents.OnClosed(IVsInfoBarUIElement infoBarUIElement)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (_cookie != 0)
                {
                    infoBarUIElement.Unadvise(_cookie);
                    _cookie = 0;
                }

                _owner.Closed(this);
            }

            void IVsInfoBarUIEvents.OnActionItemClicked(IVsInfoBarUIElement infoBarUIElement, IVsInfoBarActionItem actionItem)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                try
                {
                    _onAction?.Invoke();
                }
                catch (Exception e)
                {
                    _owner._log($"Info bar: {e}");
                }
            }
        }

        private readonly Dictionary<string, Bar> _bars = new Dictionary<string, Bar>(StringComparer.Ordinal);
        private readonly Func<Type, object?> _service;
        private readonly Action<string> _log;

        /// <param name="service">The window pane's services: its frame (<see cref="SVsWindowFrame"/>) and the shell's.</param>
        public DesignerInfoBars(Func<Type, object?> service, Action<string> log)
        {
            _service = service;
            _log = log;
        }

        /// <summary>The user closed the bar of this key.</summary>
        public event Action<string>? Dismissed;

        /// <summary>
        ///  Shows the bar of a key, in place of the one it has when the text differs (the same text is left as it is).
        ///  <paramref name="action"/> is a button's text, with what it does.
        /// </summary>
        public void Show(string key, string text, string? action = null, Action? onAction = null)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_bars.TryGetValue(key, out Bar? shown))
            {
                if (shown.Text == text)
                {
                    return;
                }

                Remove(key);
            }

            try
            {
                if (_service(typeof(SVsInfoBarUIFactory)) is IVsInfoBarUIFactory factory && Host() is IVsInfoBarHost host)
                {
                    InfoBarModel model = new InfoBarModel(
                        new[] { new InfoBarTextSpan(text) },
                        action == null ? new InfoBarActionItem[0] : new InfoBarActionItem[] { new InfoBarButton(action) },
                        KnownMonikers.StatusWarning,
                        isCloseButtonVisible: true);
                    IVsInfoBarUIElement element = factory.CreateInfoBar(model);
                    // Shown first: a bar the window did not take is not remembered as shown.
                    host.AddInfoBar(element);
                    _bars[key] = new Bar(this, key, text, element, onAction);
                }
                else
                {
                    // The output pane has the text in any case; the window has no place for it.
                    _log($"(No info bar could be shown for: {text})");
                }
            }
            catch (Exception e)
            {
                _log($"The info bar could not be shown ({e.Message}): {text}");
            }
        }

        /// <summary>Removes the bar of a key, when it has one.</summary>
        public void Remove(string key)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_bars.TryGetValue(key, out Bar? bar))
            {
                _bars.Remove(key);
                bar.Removing = true;
                try
                {
                    bar.Element.Close();
                }
                catch (Exception e)
                {
                    _log($"An info bar could not be removed: {e.Message}");
                }
            }
        }

        /// <summary>Removes every bar (the page is gone, or the designer closes).</summary>
        public void Clear()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (string key in new List<string>(_bars.Keys))
            {
                Remove(key);
            }
        }

        private void Closed(Bar bar)
        {
            if (!bar.Removing && _bars.TryGetValue(bar.Key, out Bar? current) && current == bar)
            {
                _bars.Remove(bar.Key);
                Dismissed?.Invoke(bar.Key);
            }
        }

        private IVsInfoBarHost? Host()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return _service(typeof(SVsWindowFrame)) is IVsWindowFrame frame
                && ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID7.VSFPROPID_InfoBarHost, out object host))
                ? host as IVsInfoBarHost
                : null;
        }
    }
}
