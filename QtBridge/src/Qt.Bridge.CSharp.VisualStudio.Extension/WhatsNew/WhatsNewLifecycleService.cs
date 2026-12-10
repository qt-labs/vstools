// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using Microsoft.VisualStudio.Shell;
using Qt.Bridge.CSharp.VisualStudio.Extension.Diagnostics;
using Qt.Bridge.CSharp.VisualStudio.Extension.Settings;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.WhatsNew
{
    internal sealed class WhatsNewLifecycleService
    {
        private const string OpenWhatsNewActionId = "qtbridge.whatsNew.open";
        private const string OpenQtBridgesBlogActionId = "qtbridge.whatsNew.openBlog";
        private const string DismissWhatsNewActionId = "qtbridge.whatsNew.dismiss";
        private static readonly TimeSpan MainWindowCheckInterval = TimeSpan.FromMilliseconds(250);
        // Fixed, so that a reminder replaces the one of an earlier version or session.
        private static readonly Guid ReminderNotificationId =
            new("f89787a6-f4c9-43e9-9b83-1e34fd528008");

        private readonly SettingsStore settingsStore;
        private readonly IToastNotificationService toastNotifications;
        private readonly IToolWindowNotificationService? toolWindowNotifications;
        private readonly IExtensionLog log;
        private readonly object syncLock = new();
        private readonly NotificationAction openWhatsNewReminderAction;
        private readonly NotificationAction dismissWhatsNewReminderAction;
        private readonly NotificationAction openQtBridgesBlogAction;

        private string? currentVersion;
        private bool reminderShown;

        public WhatsNewLifecycleService(
            SettingsStore stateStore,
            IToastNotificationService toastSvc,
            IToolWindowNotificationService? toolWindowNotificationsService,
            IExtensionLog extensionLog)
        {
            settingsStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
            toastNotifications = toastSvc ?? throw new ArgumentNullException(nameof(toastSvc));
            toolWindowNotifications = toolWindowNotificationsService;
            log = extensionLog ?? throw new ArgumentNullException(nameof(extensionLog));

            openWhatsNewReminderAction = new NotificationAction(
                "Open What's New", OpenWhatsNewAsync, OpenWhatsNewActionId);
            dismissWhatsNewReminderAction = new NotificationAction(
                "Dismiss", DismissWhatsNewReminderAsync, DismissWhatsNewActionId);
            openQtBridgesBlogAction = new NotificationAction(
                "Qt Bridges Blog", OpenQtBridgesBlogAsync, OpenQtBridgesBlogActionId);
        }

        public async Task InitializeAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            toolWindowNotifications?.RegisterDurableAction(openWhatsNewReminderAction);
            toolWindowNotifications?.RegisterDurableAction(dismissWhatsNewReminderAction);
            toolWindowNotifications?.RegisterDurableAction(openQtBridgesBlogAction);

            currentVersion = ExtensionVersionInfo.GetInstalledVersion();
            var lastSeenVersion = settingsStore.LastSeenVersion;
            var lastOpenedVersion = settingsStore.LastOpenedVersion;
            log.Verbose("Qt Bridge what's new lifecycle: "
                + $"currentVersion={currentVersion}, "
                + $"lastSeenVersion={lastSeenVersion ?? "<none>"}, "
                + $"lastOpenedVersion={lastOpenedVersion ?? "<none>"}.");

            if (string.Equals(lastSeenVersion, currentVersion, StringComparison.OrdinalIgnoreCase))
                return;

            if (string.IsNullOrWhiteSpace(lastSeenVersion)) {
                await OpenFirstRunPageAsync(ct);
                return;
            }

            if (!ToastWindow.IsMainWindowReady()) {
                log.Verbose("Qt Bridge What's New notification skipped during Visual Studio startup.");
                return;
            }

            settingsStore.LastSeenVersion = currentVersion;
            await ShowVersionToastAsync(
                "Qt Bridge for C# was updated",
                $"Version {currentVersion} is installed.",
                openWhatsNewReminderAction,
                ct);
        }

        private async Task OpenFirstRunPageAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            while (!ToastWindow.IsMainWindowReady()) {
                await Task.Delay(MainWindowCheckInterval, ct);
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            }

            ct.ThrowIfCancellationRequested();
            // The user may have opened What's New from the menu while the main window was loading.
            if (!string.IsNullOrWhiteSpace(settingsStore.LastSeenVersion))
                return;

            if (string.Equals(settingsStore.LastOpenedVersion, currentVersion,
                StringComparison.OrdinalIgnoreCase)) {
                settingsStore.LastSeenVersion = currentVersion;
                return;
            }

            log.Info($"Opening Qt Bridge What's New after first installation of {currentVersion}.");
            if (await Commands.WhatsNew.OpenWhatsNewPageAsync(ct, automatic: true)
                || !ToastWindow.IsMainWindowReady()
                || !string.IsNullOrWhiteSpace(settingsStore.LastSeenVersion)) {
                return;
            }

            ct.ThrowIfCancellationRequested();
            await ShowVersionToastAsync(
                "Welcome to Qt Bridge for C#",
                "The What's New page is unavailable. See what's new on the Qt Bridges blog.",
                openQtBridgesBlogAction,
                ct);
            settingsStore.LastSeenVersion = currentVersion;
        }

        public async Task AcknowledgeCurrentVersionAsync(CancellationToken ct)
        {
            var version = currentVersion ?? ExtensionVersionInfo.GetInstalledVersion();
            settingsStore.LastOpenedVersion = version;
            if (string.IsNullOrWhiteSpace(settingsStore.LastSeenVersion))
                settingsStore.LastSeenVersion = version;

            lock (syncLock) {
                reminderShown = false;
            }

            if (toolWindowNotifications != null)
                await toolWindowNotifications.DismissAsync(ReminderNotificationId, ct);
        }

        private Task ShowVersionToastAsync(string title, string detail,
            NotificationAction openAction, CancellationToken ct)
        {
            return toastNotifications.ShowAsync(
                title,
                detail,
                ct,
                primary: openAction,
                secondary: dismissWhatsNewReminderAction,
                onClosed: (reason, closedCt) => OnToastClosedAsync(title, openAction, reason,
                    closedCt),
                waitForMainWindow: false);
        }

        private Task OnToastClosedAsync(string title, NotificationAction openAction,
            ToastCloseReason reason, CancellationToken ct)
        {
            return reason switch
            {
                ToastCloseReason.TimedOut => ShowToolWindowReminderAsync(title, openAction, ct),
                ToastCloseReason.Dismissed => LogToastDismissedAsync(),
                _ => Task.CompletedTask
            };
        }

        private async Task ShowToolWindowReminderAsync(string title, NotificationAction openAction,
            CancellationToken ct)
        {
            if (toolWindowNotifications == null || string.IsNullOrWhiteSpace(currentVersion)) {
                log.Verbose("Qt Bridge what's new reminder skipped because the tool window "
                    + "notification service is not available.");
                return;
            }

            lock (syncLock) {
                if (reminderShown)
                    return;
            }

            log.Info("Qt Bridge What's New reminder promoted to the Notifications tool "
                + $"window for version {currentVersion}.");
            var notificationId = await toolWindowNotifications.ShowAsync(
                title,
                $"Version {currentVersion} is installed. Learn what changed.",
                [openAction, dismissWhatsNewReminderAction],
                ct,
                ReminderNotificationId);

            if (notificationId == null)
                return;

            lock (syncLock) {
                reminderShown = true;
            }
        }

        private static Task OpenWhatsNewAsync(CancellationToken ct) =>
            Commands.WhatsNew.OpenWhatsNewPageAsync(ct);

        private async Task OpenQtBridgesBlogAsync(CancellationToken ct)
        {
            await Commands.WhatsNew.OpenQtBridgesBlogAsync(ct);
            await AcknowledgeCurrentVersionAsync(ct);
        }

        private Task DismissWhatsNewReminderAsync(CancellationToken ct)
        {
            lock (syncLock) {
                reminderShown = false;
            }

            if (!string.IsNullOrWhiteSpace(currentVersion)) {
                log.Info("Qt Bridge What's New reminder dismissed from the Notifications tool "
                    + $"window for version {currentVersion}.");
            }
            return Task.CompletedTask;
        }

        private Task LogToastDismissedAsync()
        {
            if (!string.IsNullOrWhiteSpace(currentVersion))
                log.Info($"Qt Bridge What's New toast dismissed for version {currentVersion}.");
            return Task.CompletedTask;
        }
    }
}
