// Copyright (C) 2025 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Qt.VisualStudio.Shared.Notifications;

namespace QtVsTools.VisualStudio
{
    using Core;

    /// <summary>
    /// An InfoBar message of Qt VS Tools: shown again after it was closed, logged on each show.
    /// </summary>
    public abstract class InfoBarMessage
    {
        protected abstract ImageMoniker Icon { get; }
        protected abstract TextSpan[] Text { get; }
        protected virtual Hyperlink[] Hyperlinks => Array.Empty<Hyperlink>();

        /// <summary> Whether the actions appear as buttons instead of links. </summary>
        protected virtual bool ShowActionsAsButtons => false;

        public class TextSpan
        {
            public string Text { get; set; }
            public bool Bold { get; set; }
            public bool Italic { get; set; }
            public bool Underline { get; set; }
            public static implicit operator TextSpan(string text) => new() { Text = text };
        }

        public class TextSpacer : TextSpan
        {
            public TextSpacer(int spaces)
            {
                Text = new string(' ', spaces);
            }
        }

        public class Hyperlink
        {
            public string Text { get; set; }
            public bool CloseInfoBar { get; set; }
            public Action OnClicked { get; set; }
        }

        private readonly IVsInfoBarHost host;
        private InfoBar infoBar;

        public InfoBarMessage(IVsInfoBarHost host = null)
        {
            this.host = host;
        }

        public virtual void Show()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (IsOpen)
                return;

            var style = ShowActionsAsButtons ? InfoBarActionStyle.Button : InfoBarActionStyle.Link;
            infoBar = new InfoBar(Icon,
                (Text ?? Array.Empty<TextSpan>()).Select(span =>
                    new InfoBarText(span.Text, span.Bold, span.Italic, span.Underline)),
                (Hyperlinks ?? Array.Empty<Hyperlink>()).Select(link =>
                    new NotificationAction(link.Text, _ =>
                    {
                        link.OnClicked?.Invoke();
                        return Task.CompletedTask;
                    }, style: style, closesInfoBar: link.CloseInfoBar)),
                Messages.FileLog);
            infoBar.Closed += (_, _) => OnClosed();
            Log(infoBar.PlainText);
            infoBar.Show(host ?? VsShell.InfoBarHost);
        }

        public virtual void Close()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            infoBar?.Close();
        }

        public bool IsOpen => infoBar?.IsOpen == true;

        protected virtual void OnClosed()
        { }

        private void Log(string text)
        {
            var message = $"InfoBar: {text}";
            if (Icon.Equals(KnownMonikers.StatusError))
                Messages.FileLog.Error(message);
            else if (Icon.Equals(KnownMonikers.StatusWarning))
                Messages.FileLog.Warning(message);
            else
                Messages.FileLog.Info(message);
        }
    }
}
