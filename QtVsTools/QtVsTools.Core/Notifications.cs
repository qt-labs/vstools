// Copyright (C) 2025 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Qt.VisualStudio.Shared.Notifications;

namespace QtVsTools.Core
{
    using Common;
    using Options;
    using QtVsTools.Common;
    using VisualStudio;

    public static partial class Notifications
    {
        static LazyFactory StaticLazy { get; } = new();

        public static NoQtVersion NoQtVersion
            => StaticLazy.Get(() => NoQtVersion, () => new NoQtVersion());

        public static NotifyMessage NotifyMessage
            => StaticLazy.Get(() => NotifyMessage, () => new NotifyMessage());

        private const string ProductName = "Qt Visual Studio Tools";
        private static readonly Guid InstalledNotificationId =
            new("1399a94e-2ebc-4351-89f2-f24535134333");
        private const string ReleaseNotesUrl =
            "https://code.qt.io/cgit/qt-labs/vstools.git/tree/QtVsTools/Changelog";

        private static readonly NotificationAction ReleaseNotes = new("Release Notes", _ =>
        {
            VsShellUtilities.OpenSystemBrowser(ReleaseNotesUrl);
            return Task.CompletedTask;
        }, "installed.releaseNotes", closesInfoBar: false);

        private static readonly NotificationAction DontShowInstalled = new("Don't show again",
            _ =>
            {
                QtOptionsPage.NotifyInstalled = false;
                QtOptionsPage.SaveSettingsToStorageStatic();
                return Task.CompletedTask;
            }, "installed.dontShowAgain");

        /// <summary>
        /// The actions of durable tool window notifications, which the tool window can invoke
        /// in later sessions.
        /// </summary>
        internal static NotificationAction[] DurableActions =>
            new[] { ReleaseNotes, DontShowInstalled };

        /// <summary>
        /// Tells that this version was recently installed: a toast, and if it times out
        /// unnoticed, an entry in the Visual Studio Notifications tool window.
        /// </summary>
        public static async Task ShowInstalledAsync(CancellationToken ct)
        {
            var log = Messages.FileLog;
            var detail = $"Version {Version.USER_VERSION} was recently installed.";
            log.Info($"Notification: {detail}");

            var toast = new ToastNotificationService(new InfoBarNotificationService(log), log);
            await toast.ShowAsync(ProductName, detail, ct, ReleaseNotes, DontShowInstalled,
                async (reason, closedCt) =>
                {
                    if (reason != ToastCloseReason.TimedOut)
                        return;
                    if (QtVsToolsNotificationProvider.Notifications is { } notifications) {
                        await notifications.ShowAsync(ProductName, detail, DurableActions,
                            closedCt, InstalledNotificationId);
                    }
                });
        }
    }

    public class NoQtVersion : InfoBarMessage
    {
        protected override ImageMoniker Icon => KnownMonikers.StatusWarning;

        protected override TextSpan[] Text => new TextSpan[]
        {
            new() { Bold = true, Text = "Qt Visual Studio Tools" },
            new TextSpacer(2),
            Utils.EmDash,
            new TextSpacer(2),
            "You must select a Qt version to use for development."
        };

        protected override Hyperlink[] Hyperlinks => new Hyperlink[]
        {
            new()
            {
                Text = "Select Qt version...",
                CloseInfoBar = false,
                OnClicked = () =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    if (VsShell.TryOpenUnifiedSettings("qt.vsTools.versions"))
                        return;
                    if (VsServiceProvider.Instance is AsyncPackage package)
                        package.ShowOptionPage(typeof(Options.QtVersionsPage));
                }
            }
        };
    }

    public class NotifyMessage : InfoBarMessage
    {
        public void Show(Message message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            message.Setup(this);
            Close();
            base.Show();
        }

        public void Show(string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Show(new Message { text });
        }

        public new void Show()
        {
            throw new NotSupportedException();
        }

        public class Message : IEnumerable
        {
            private ImageMoniker MessageIcon { get; set; } = KnownMonikers.StatusInformation;

            public void Add(ImageMoniker icon)
            {
                MessageIcon = icon;
            }

            public void Add(TextSpan text)
            {
                MessageText.Add(text);
            }

            public void Add(string text)
            {
                MessageText.Add(text);
            }

            public void Add(Hyperlink hyperlink)
            {
                MessageHyperlinks.Add(hyperlink);
            }

            public void Setup(NotifyMessage notifyMessage)
            {
                notifyMessage.MessageIcon = MessageIcon;
                notifyMessage.MessageText = MessageText;
                notifyMessage.MessageHyperlinks = MessageHyperlinks;
            }

            private List<TextSpan> MessageText { get; set; } = new()
            {
                new TextSpan { Bold = true, Text = "Qt Visual Studio Tools" },
                new TextSpacer(2),
                Utils.EmDash,
                new TextSpacer(2),
            };
            private List<Hyperlink> MessageHyperlinks { get; set; } = new();

            IEnumerator IEnumerable.GetEnumerator()
            {
                throw new NotSupportedException();
            }
        }

        private ImageMoniker MessageIcon { get; set; } = KnownMonikers.StatusInformation;
        protected override ImageMoniker Icon => MessageIcon;

        private List<TextSpan> MessageText { get; set; } = new();
        protected override TextSpan[] Text => MessageText.ToArray();

        private List<Hyperlink> MessageHyperlinks { get; set; } = new();
        protected override Hyperlink[] Hyperlinks => MessageHyperlinks.ToArray();
    }

    public class NotifyDetach : InfoBarMessage
    {
        private Action DetachAction { get; }
        private Action StopDetachAction { get; }

        public NotifyDetach(Action detachAction, Action stopDetachAction, IVsInfoBarHost host = null)
            : base(host)
        {
            DetachAction = detachAction;
            StopDetachAction = stopDetachAction;
        }

        protected override ImageMoniker Icon => KnownMonikers.StatusInformation;

        protected override TextSpan[] Text => new TextSpan[]
        {
            new() { Bold = true, Text = "Qt Visual Studio Tools" },
            new TextSpacer(2),
            Utils.EmDash,
            new TextSpacer(2),
            "This window is detachable. Click detach to launch in a separate window."
        };

        protected override Hyperlink[] Hyperlinks => new Hyperlink[]
        {
            new()
            {
                Text = "Detach",
                CloseInfoBar = false,
                OnClicked = DetachAction
            },
            new()
            {
                Text = "Don't show again",
                CloseInfoBar = true,
                OnClicked = StopDetachAction
            }
        };
    }
}
