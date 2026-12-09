// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary> A part of the text of an InfoBar, with its format. </summary>
    internal sealed class InfoBarText
    {
        public InfoBarText(string text, bool bold = false, bool italic = false,
            bool underline = false)
        {
            Text = text;
            Bold = bold;
            Italic = italic;
            Underline = underline;
        }

        public string Text { get; }
        public bool Bold { get; }
        public bool Italic { get; }
        public bool Underline { get; }

        public static implicit operator InfoBarText(string text) => new InfoBarText(text);
    }

    /// <summary>
    /// One InfoBar: shown in the main window or another host, closed by the user, an action or
    /// <see cref="Close"/>. Use on the UI thread.
    /// </summary>
    internal sealed class InfoBar : IVsInfoBarUIEvents
    {
        private readonly ImageMoniker icon;
        private readonly IReadOnlyList<InfoBarText> text;
        private readonly IReadOnlyList<NotificationAction> actions;
        private readonly IExtensionLog log;
        private IVsInfoBarUIElement? element;
        private uint cookie;

        public InfoBar(ImageMoniker icon, IEnumerable<InfoBarText> text,
            IEnumerable<NotificationAction> actions, IExtensionLog log)
        {
            this.icon = icon;
            this.text = text.ToList();
            this.actions = actions.ToList();
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary> The text without format, for logs. </summary>
        public string PlainText => string.Concat(text.Select(span => span.Text));

        public bool IsOpen => element != null;

        public event EventHandler? Closed;

        /// <summary>
        /// The InfoBar host of the Visual Studio main window, or <c>null</c> if there is none.
        /// </summary>
        public static IVsInfoBarHost? MainWindowHost
        {
            get {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (Package.GetGlobalService(typeof(SVsShell)) is not IVsShell shell)
                    return null;
                shell.GetProperty((int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost,
                    out var host);
                return host as IVsInfoBarHost;
            }
        }

        /// <summary>
        /// Shows the InfoBar in <paramref name="host"/>, or in the main window; returns whether
        /// it is open.
        /// </summary>
        public bool Show(IVsInfoBarHost? host = null)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (element != null)
                return true;

            host ??= MainWindowHost;
            if (host == null
                || Package.GetGlobalService(typeof(SVsInfoBarUIFactory))
                    is not IVsInfoBarUIFactory factory) {
                return false;
            }

            var spans = text.Select(span =>
                new InfoBarTextSpan(span.Text, span.Bold, span.Italic, span.Underline));
            var items = actions.Select<NotificationAction, IVsInfoBarActionItem>(action =>
                action.Style == InfoBarActionStyle.Link
                    ? new InfoBarHyperlink(action.Text, action)
                    : new InfoBarButton(action.Text, action));
            var model = new InfoBarModel(spans, items, icon, isCloseButtonVisible: true);

            element = factory.CreateInfoBar(model);
            if (element == null)
                return false;
            element.Advise(this, out cookie);
            host.AddInfoBar(element);
            return true;
        }

        public void Close()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            element?.Close();
        }

        void IVsInfoBarUIEvents.OnClosed(IVsInfoBarUIElement infoBarUIElement)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (element == null)
                return;
            element.Unadvise(cookie);
            element = null;
            cookie = 0;
            Closed?.Invoke(this, EventArgs.Empty);
        }

        void IVsInfoBarUIEvents.OnActionItemClicked(IVsInfoBarUIElement infoBarUIElement,
            IVsInfoBarActionItem actionItem)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (actionItem.ActionContext is NotificationAction action)
                _ = ExecuteActionAsync(action);
        }

        private async Task ExecuteActionAsync(NotificationAction action)
        {
            try {
                await action.ExecuteAsync(CancellationToken.None);
                if (!action.ClosesInfoBar)
                    return;
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                Close();
            } catch (Exception ex) {
                log.Warning($"Notifications: action '{action.Text}' of InfoBar '{PlainText}' "
                    + $"failed: {ex.Message}");
            }
        }
    }
}
