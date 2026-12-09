// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Qt.VisualStudio.Shared.Notifications
{
    internal interface IInfoBarNotificationService
    {
        Task ShowInfoAsync(string key, string message, CancellationToken ct);
        Task ShowInfoAsync(string key, string message, IEnumerable<NotificationAction> actions,
            CancellationToken ct);

        Task ShowWarningAsync(string key, string message, CancellationToken ct);
        Task ShowWarningAsync(string key, string message,
            IEnumerable<NotificationAction> actions, CancellationToken ct);

        Task ShowErrorAsync(string key, string message, CancellationToken ct);
        Task ShowErrorAsync(string key, string message, IEnumerable<NotificationAction> actions,
            CancellationToken ct);

        Task DismissAsync(string key, CancellationToken ct);

        void DismissAndReset(string key);
    }

    /// <summary>
    /// Shows non-modal InfoBars in the main window of Visual Studio, each key at most once per
    /// session, and logs every notification.
    /// </summary>
    internal sealed class InfoBarNotificationService : IInfoBarNotificationService
    {
        private readonly IExtensionLog log;
        private readonly Dictionary<string, NotificationState> notifications =
            new Dictionary<string, NotificationState>();
        private readonly object notificationsLock = new object();

        public InfoBarNotificationService(IExtensionLog log)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        private sealed class NotificationState
        {
            public bool WasShown { get; set; }
            public IVsInfoBarUIElement? ActiveInfoBar { get; set; }
        }

        public Task ShowInfoAsync(string key, string message, CancellationToken ct) =>
            ShowInfoAsync(key, message, Array.Empty<NotificationAction>(), ct);

        public async Task ShowInfoAsync(string key, string message,
            IEnumerable<NotificationAction> actions, CancellationToken ct)
        {
            log.Info($"Notification[{key}]: {message}");
            if (TryMarkNotified(key)) {
                await ShowInfoBarSafeAsync(key, message, KnownMonikers.StatusInformation, actions,
                    ct);
            }
        }

        public Task ShowWarningAsync(string key, string message, CancellationToken ct) =>
            ShowWarningAsync(key, message, Array.Empty<NotificationAction>(), ct);

        public async Task ShowWarningAsync(string key, string message,
            IEnumerable<NotificationAction> actions, CancellationToken ct)
        {
            log.Warning($"Notification[{key}]: {message}");
            if (TryMarkNotified(key))
                await ShowInfoBarSafeAsync(key, message, KnownMonikers.StatusWarning, actions, ct);
        }

        public Task ShowErrorAsync(string key, string message, CancellationToken ct) =>
            ShowErrorAsync(key, message, Array.Empty<NotificationAction>(), ct);

        public async Task ShowErrorAsync(string key, string message,
            IEnumerable<NotificationAction> actions, CancellationToken ct)
        {
            log.Error($"Notification[{key}]: {message}");
            if (TryMarkNotified(key))
                await ShowInfoBarSafeAsync(key, message, KnownMonikers.StatusError, actions, ct);
        }

        public async Task DismissAsync(string key, CancellationToken ct)
        {
            IVsInfoBarUIElement infoBar;
            lock (notificationsLock) {
                if (!notifications.TryGetValue(key, out var state) || state.ActiveInfoBar == null)
                    return;
                infoBar = state.ActiveInfoBar;
                state.ActiveInfoBar = null;
            }

            await CloseAsync(key, infoBar, ct);
        }

        public void DismissAndReset(string key)
        {
            IVsInfoBarUIElement? infoBar;
            lock (notificationsLock) {
                if (!notifications.TryGetValue(key, out var state))
                    return;
                infoBar = state.ActiveInfoBar;
                notifications.Remove(key);
            }
            if (infoBar != null)
                _ = CloseAsync(key, infoBar, CancellationToken.None);
        }

        private async Task CloseAsync(string key, IVsInfoBarUIElement infoBar,
            CancellationToken ct)
        {
            try {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
                infoBar.Close();
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                log.Warning($"Notifications: failed to dismiss InfoBar '{key}': {ex.Message}");
            }
        }

        private bool TryMarkNotified(string key)
        {
            lock (notificationsLock) {
                if (!notifications.TryGetValue(key, out var state)) {
                    state = new NotificationState();
                    notifications.Add(key, state);
                }
                if (state.WasShown || state.ActiveInfoBar != null)
                    return false;

                state.WasShown = true;
                return true;
            }
        }

        private async Task ShowInfoBarSafeAsync(string key, string message, ImageMoniker image,
            IEnumerable<NotificationAction> actions, CancellationToken ct)
        {
            try {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

                if (Package.GetGlobalService(typeof(SVsShell)) is not IVsShell vsShell)
                    return;

                vsShell.GetProperty((int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost,
                    out var host);
                if (host is not IVsInfoBarHost infoBarHost)
                    return;

                if (Package.GetGlobalService(typeof(SVsInfoBarUIFactory))
                    is not IVsInfoBarUIFactory factory) {
                    return;
                }

                var actionItems = actions.Select(action => new InfoBarButton(action.Text, action));
                var model = new InfoBarModel(message, actionItems, image,
                    isCloseButtonVisible: true);

                var uiElement = factory.CreateInfoBar(model);
                if (uiElement == null)
                    return;

                var events = new InfoBarEvents(log, key, RemoveActiveInfoBar);
                uiElement.Advise(events, out var cookie);
                events.Initialize(cookie);
                bool wanted;
                lock (notificationsLock) {
                    // The key was reset since TryMarkNotified; its bar is not wanted.
                    wanted = notifications.TryGetValue(key, out var state);
                    if (wanted)
                        state!.ActiveInfoBar = uiElement;
                }
                if (!wanted) {
                    uiElement.Unadvise(cookie);
                    return;
                }
                infoBarHost.AddInfoBar(uiElement);
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                log.Warning($"Notifications: failed to show InfoBar '{key}': {ex.Message}");
            }
        }

        private void RemoveActiveInfoBar(string key, IVsInfoBarUIElement infoBarUiElement)
        {
            lock (notificationsLock) {
                if (!notifications.TryGetValue(key, out var state))
                    return;
                if (!ReferenceEquals(state.ActiveInfoBar, infoBarUiElement))
                    return;

                state.ActiveInfoBar = null;
                if (!state.WasShown)
                    notifications.Remove(key);
            }
        }

        private sealed class InfoBarEvents : IVsInfoBarUIEvents
        {
            private readonly IExtensionLog log;
            private readonly string key;
            private readonly Action<string, IVsInfoBarUIElement> onClosed;
            private uint cookie;

            public InfoBarEvents(IExtensionLog log, string key,
                Action<string, IVsInfoBarUIElement> onClosed)
            {
                this.log = log;
                this.key = key;
                this.onClosed = onClosed;
            }

            public void Initialize(uint eventCookie)
            {
                cookie = eventCookie;
            }

            public void OnClosed(IVsInfoBarUIElement infoBarUiElement)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                onClosed(key, infoBarUiElement);
                if (cookie == 0)
                    return;
                infoBarUiElement.Unadvise(cookie);
                cookie = 0;
            }

            public void OnActionItemClicked(IVsInfoBarUIElement infoBarUiElement,
                IVsInfoBarActionItem actionItem)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (actionItem.ActionContext is not NotificationAction action)
                    return;

                _ = ExecuteActionAsync(action, infoBarUiElement, CancellationToken.None);
            }

            private async Task ExecuteActionAsync(NotificationAction action,
                IVsInfoBarUIElement infoBarUiElement, CancellationToken ct)
            {
                try {
                    await action.ExecuteAsync(ct);
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
                    infoBarUiElement.Close();
                } catch (Exception ex) {
                    log.Warning($"Notifications: action '{action.Text}' failed: {ex.Message}");
                }
            }
        }
    }
}
