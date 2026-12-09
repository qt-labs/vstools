// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Shell;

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
    /// Shows InfoBars in the main window of Visual Studio from any thread, each key at most
    /// once per session, and logs every notification.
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
            public InfoBar? ActiveInfoBar { get; set; }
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
            InfoBar infoBar;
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
            InfoBar? infoBar;
            lock (notificationsLock) {
                if (!notifications.TryGetValue(key, out var state))
                    return;
                infoBar = state.ActiveInfoBar;
                notifications.Remove(key);
            }
            if (infoBar != null)
                _ = CloseAsync(key, infoBar, CancellationToken.None);
        }

        private async Task CloseAsync(string key, InfoBar infoBar, CancellationToken ct)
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

        private async Task ShowInfoBarSafeAsync(string key, string message, ImageMoniker icon,
            IEnumerable<NotificationAction> actions, CancellationToken ct)
        {
            try {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

                var infoBar = new InfoBar(icon, new InfoBarText[] { message }, actions, log);
                lock (notificationsLock) {
                    // The key was reset since TryMarkNotified; its bar is not wanted.
                    if (!notifications.TryGetValue(key, out var state))
                        return;
                    state.ActiveInfoBar = infoBar;
                }
                infoBar.Closed += (_, _) => RemoveActiveInfoBar(key, infoBar);
                if (!infoBar.Show())
                    RemoveActiveInfoBar(key, infoBar);
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                log.Warning($"Notifications: failed to show InfoBar '{key}': {ex.Message}");
            }
        }

        private void RemoveActiveInfoBar(string key, InfoBar infoBar)
        {
            lock (notificationsLock) {
                if (!notifications.TryGetValue(key, out var state))
                    return;
                if (!ReferenceEquals(state.ActiveInfoBar, infoBar))
                    return;

                state.ActiveInfoBar = null;
                if (!state.WasShown)
                    notifications.Remove(key);
            }
        }
    }
}
