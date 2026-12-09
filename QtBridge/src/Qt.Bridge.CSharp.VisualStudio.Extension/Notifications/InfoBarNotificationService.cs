// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Qt.Bridge.CSharp.VisualStudio.Extension.Diagnostics;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Notifications
{
    /// <summary>
    /// Shows rate-limited, non-modal Visual Studio InfoBar notifications for user-facing failures.
    /// </summary>
    internal sealed class InfoBarNotificationService(IExtensionLog log)
        : IInfoBarNotificationService
    {
        private readonly IExtensionLog log = log ?? throw new ArgumentNullException(nameof(log));
        private readonly Dictionary<string, NotificationState> notifications = [];
        private readonly object notificationsLock = new();

        private sealed class NotificationState
        {
            public bool WasShown { get; set; }
            public IVsInfoBarUIElement? ActiveInfoBar { get; set; }
        }

        public async Task ShowInfoAsync(string key, string message, CancellationToken ct) =>
            await ShowInfoAsync(key, message, [], ct);

        public async Task ShowInfoAsync(
            string key,
            string message,
            IEnumerable<NotificationAction> actions,
            CancellationToken ct)
        {
            log.Info($"Notification[{key}]: {message}");
            if (TryMarkNotified(key)) {
                await ShowInfoBarSafeAsync(key, message, KnownMonikers.StatusInformation, actions,
                    ct);
            }
        }

        public async Task ShowWarningAsync(string key, string message, CancellationToken ct) =>
            await ShowWarningAsync(key, message, [], ct);

        public async Task ShowWarningAsync(
            string key,
            string message,
            IEnumerable<NotificationAction> actions,
            CancellationToken ct)
        {
            log.Warning($"Notification[{key}]: {message}");
            if (TryMarkNotified(key))
                await ShowInfoBarSafeAsync(key, message, KnownMonikers.StatusWarning, actions, ct);
        }

        public async Task ShowErrorAsync(string key, string message, CancellationToken ct) =>
            await ShowErrorAsync(key, message, [], ct);

        public async Task ShowErrorAsync(
            string key,
            string message,
            IEnumerable<NotificationAction> actions,
            CancellationToken ct)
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

        private async Task CloseAsync(string key, IVsInfoBarUIElement infoBar, CancellationToken ct)
        {
            try {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
                infoBar.Close();
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                log.Warning($"Qt Bridge: failed to dismiss InfoBar notification '{key}': "
                    + $"{ex.Message}");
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

        private async Task ShowInfoBarSafeAsync(
            string key,
            string message,
            ImageMoniker image,
            IEnumerable<NotificationAction> actions,
            CancellationToken ct)
        {
            try {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

                if (Package.GetGlobalService(typeof(SVsShell)) is not IVsShell vsShell)
                    return;

                vsShell.GetProperty((int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost, out var host);
                if (host is not IVsInfoBarHost infoBarHost)
                    return;

                var tmp = Package.GetGlobalService(typeof(SVsInfoBarUIFactory));
                if (tmp is not IVsInfoBarUIFactory factory)
                    return;

                var actionItems = actions.Select(action => new InfoBarButton(action.Text, action));
                var model = new InfoBarModel(message, actionItems, image, isCloseButtonVisible: true);

                var uiElement = factory.CreateInfoBar(model);
                if (uiElement != null) {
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
                }
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                log.Warning($"Qt Bridge: failed to show InfoBar notification: {ex.Message}");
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

        private sealed class InfoBarEvents(
            IExtensionLog log,
            string key,
            Action<string, IVsInfoBarUIElement> onClosed) : IVsInfoBarUIEvents
        {
            private readonly IExtensionLog log = log ?? throw new ArgumentNullException(nameof(log));
            private readonly string key = key ?? throw new ArgumentNullException(nameof(key));
            private readonly Action<string, IVsInfoBarUIElement> onClosed = onClosed
                ?? throw new ArgumentNullException(nameof(onClosed));
            private uint cookie;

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

            public void OnActionItemClicked(
                IVsInfoBarUIElement infoBarUiElement,
                IVsInfoBarActionItem actionItem)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (actionItem.ActionContext is not NotificationAction action)
                    return;

                _ = ExecuteActionAsync(action, infoBarUiElement, CancellationToken.None);
            }

            private async Task ExecuteActionAsync(
                NotificationAction action,
                IVsInfoBarUIElement infoBarUiElement,
                CancellationToken ct)
            {
                try {
                    await action.ExecuteAsync(ct);
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
                    infoBarUiElement.Close();
                } catch (Exception ex) {
                    log.Warning($"Qt Bridge: notification action '{action.Text}' failed: "
                        + $"{ex.Message}");
                }
            }
        }
    }
}
