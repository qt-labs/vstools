// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Qt.VisualStudio.Shared.Notifications;

namespace Qt.VisualStudio.Shared.WhatsNew
{
    /// <summary>
    /// Shows What's New of an extension: opens the page on the first start, announces an update
    /// by toast, and by a reminder in the Notifications window if the toast times out unnoticed.
    /// </summary>
    internal sealed class WhatsNewService
    {
        private const string LightPageName = "whatsnew-light.html";
        private const string DarkPageName = "whatsnew-dark.html";
        private static readonly TimeSpan MainWindowCheckInterval = TimeSpan.FromMilliseconds(250);
        private static readonly TimeSpan ToolWindowCreationTimeout = TimeSpan.FromSeconds(10);

        private readonly AsyncPackage package;
        private readonly Type windowType;
        private readonly WhatsNewIdentity identity;
        private readonly IWhatsNewState state;
        private readonly IToastNotificationService toastNotifications;
        private readonly IToolWindowNotificationService? toolWindowNotifications;
        private readonly IExtensionLog log;
        private readonly object syncLock = new();
        private readonly NotificationAction openWhatsNewReminderAction;
        private readonly NotificationAction dismissWhatsNewReminderAction;
        private readonly NotificationAction openFallbackAction;

        private WhatsNewWindowPane? window;
        private bool reminderShown;

        /// <param name="windowType">The <see cref="WhatsNewWindowPane"/> of the extension.</param>
        public WhatsNewService(
            AsyncPackage package,
            Type windowType,
            WhatsNewIdentity identity,
            IWhatsNewState state,
            IToastNotificationService toastNotifications,
            IToolWindowNotificationService? toolWindowNotifications,
            IExtensionLog log)
        {
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            this.windowType = windowType ?? throw new ArgumentNullException(nameof(windowType));
            this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.state = state ?? throw new ArgumentNullException(nameof(state));
            this.toastNotifications = toastNotifications
                ?? throw new ArgumentNullException(nameof(toastNotifications));
            this.toolWindowNotifications = toolWindowNotifications;
            this.log = log ?? throw new ArgumentNullException(nameof(log));

            openWhatsNewReminderAction = new NotificationAction("Open What's New", ct =>
                OpenAsync(ct), identity.ActionIdPrefix + ".open");
            dismissWhatsNewReminderAction = new NotificationAction("Dismiss",
                DismissWhatsNewReminderAsync, identity.ActionIdPrefix + ".dismiss");
            openFallbackAction = new NotificationAction(identity.Fallback.ActionLabel,
                OpenFallbackAndAcknowledgeAsync, identity.Fallback.ActionId);
        }

        private string ProductName => identity.ProductName;
        private string CurrentVersion => identity.CurrentVersion;

        public async Task InitializeAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            toolWindowNotifications?.RegisterDurableAction(openWhatsNewReminderAction);
            toolWindowNotifications?.RegisterDurableAction(dismissWhatsNewReminderAction);
            toolWindowNotifications?.RegisterDurableAction(openFallbackAction);

            var lastSeenVersion = state.LastSeenVersion;
            var lastOpenedVersion = state.LastOpenedVersion;
            log.Verbose($"{ProductName} What's New lifecycle: "
                + $"currentVersion={CurrentVersion}, "
                + $"lastSeenVersion={lastSeenVersion ?? "<none>"}, "
                + $"lastOpenedVersion={lastOpenedVersion ?? "<none>"}.");

            switch (WhatsNewPage.GetStartup(lastSeenVersion, CurrentVersion)) {
            case WhatsNewStartup.None:
                return;
            case WhatsNewStartup.FirstRun:
                await OpenFirstRunPageAsync(ct);
                return;
            }

            if (!ToastWindow.IsMainWindowReady()) {
                log.Verbose($"{ProductName} What's New notification skipped during Visual Studio "
                    + "startup.");
                return;
            }

            state.LastSeenVersion = CurrentVersion;
            await ShowVersionToastAsync(
                $"{ProductName} was updated",
                $"Version {CurrentVersion} is installed.",
                openWhatsNewReminderAction,
                ct);
        }

        /// <summary>
        /// Opens the What's New page, or the fallback web page where it cannot be shown.
        /// </summary>
        /// <param name="automatic">Opened without a user action: no fallback, return false.</param>
        public async Task<bool> OpenAsync(CancellationToken ct, bool automatic = false)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            try {
                if (!TryPreparePages(out var lightPath, out var darkPath, out var errorMsg))
                    throw new InvalidOperationException(errorMsg);
                await OpenWebViewAsync(lightPath, darkPath, ct);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                log.Warning($"Could not open What's New in WebView2: {ex}");
                if (automatic)
                    return false;
                await OpenFallbackAsync(ct);
            }

            await AcknowledgeCurrentVersionAsync(ct);
            return true;
        }

        /// <summary> Shows the open page in the new theme. </summary>
        public void RefreshForThemeChange()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (window is not { IsVisible: true } visible
                || !TryPreparePages(out var lightPath, out var darkPath, out _)) {
                return;
            }

            visible.Navigate(GetThemePath(lightPath, darkPath));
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
            if (!string.IsNullOrWhiteSpace(state.LastSeenVersion))
                return;

            if (string.Equals(state.LastOpenedVersion, CurrentVersion,
                StringComparison.OrdinalIgnoreCase)) {
                state.LastSeenVersion = CurrentVersion;
                return;
            }

            log.Info($"Opening {ProductName} What's New after first installation of "
                + $"{CurrentVersion}.");
            if (await OpenAsync(ct, automatic: true)
                || !ToastWindow.IsMainWindowReady()
                || !string.IsNullOrWhiteSpace(state.LastSeenVersion)) {
                return;
            }

            ct.ThrowIfCancellationRequested();
            await ShowVersionToastAsync(
                $"Welcome to {ProductName}",
                $"The What's New page is unavailable. See what's new on {identity.Fallback.Name}.",
                openFallbackAction,
                ct);
            state.LastSeenVersion = CurrentVersion;
        }

        private async Task AcknowledgeCurrentVersionAsync(CancellationToken ct)
        {
            state.LastOpenedVersion = CurrentVersion;
            if (string.IsNullOrWhiteSpace(state.LastSeenVersion))
                state.LastSeenVersion = CurrentVersion;

            lock (syncLock) {
                reminderShown = false;
            }

            if (toolWindowNotifications != null)
                await toolWindowNotifications.DismissAsync(identity.ReminderNotificationId, ct);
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
            if (toolWindowNotifications == null) {
                log.Verbose($"{ProductName} What's New reminder skipped because the tool window "
                    + "notification service is not available.");
                return;
            }

            lock (syncLock) {
                if (reminderShown)
                    return;
            }

            log.Info($"{ProductName} What's New reminder promoted to the Notifications tool "
                + $"window for version {CurrentVersion}.");
            var notificationId = await toolWindowNotifications.ShowAsync(
                title,
                $"Version {CurrentVersion} is installed. Learn what changed.",
                [openAction, dismissWhatsNewReminderAction],
                ct,
                identity.ReminderNotificationId);

            if (notificationId == null)
                return;

            lock (syncLock) {
                reminderShown = true;
            }
        }

        private async Task OpenFallbackAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            VsShellUtilities.OpenSystemBrowser(identity.Fallback.Url);
        }

        private async Task OpenFallbackAndAcknowledgeAsync(CancellationToken ct)
        {
            await OpenFallbackAsync(ct);
            await AcknowledgeCurrentVersionAsync(ct);
        }

        private Task DismissWhatsNewReminderAsync(CancellationToken ct)
        {
            lock (syncLock) {
                reminderShown = false;
            }

            log.Info($"{ProductName} What's New reminder dismissed from the Notifications tool "
                + $"window for version {CurrentVersion}.");
            return Task.CompletedTask;
        }

        private Task LogToastDismissedAsync()
        {
            log.Info($"{ProductName} What's New toast dismissed for version {CurrentVersion}.");
            return Task.CompletedTask;
        }

        private void HandlePageLink(string url)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (WhatsNewPage.GetExternalLink(url) is { } link) {
                VsShellUtilities.OpenSystemBrowser(link);
                return;
            }

            if (WhatsNewPage.GetAction(url, identity.PageActionScheme) is not {} action)
                return;

            if (identity.PageActions.TryGetValue(action, out var run))
                run();
        }

        private async Task OpenWebViewAsync(string lightPath, string darkPath,
            CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
                ct, package.DisposalToken);
            var pane = await FindWindowAsync(lifetime.Token);
            if (pane.Frame is not IVsWindowFrame frame)
                throw new InvalidOperationException("The What's New window has no frame.");

            lifetime.Token.ThrowIfCancellationRequested();
            ErrorHandler.ThrowOnFailure(frame.Show());
            try {
                await pane.InitializeBrowserAsync(identity.DataDirectory, HandlePageLink,
                    lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                pane.Navigate(GetThemePath(lightPath, darkPath));
                window = pane;
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                frame.Hide();
                throw;
            }
        }

        private async Task<WhatsNewWindowPane> FindWindowAsync(CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ToolWindowCreationTimeout);
            try {
                var pane = await package.FindToolWindowAsync(windowType, 0, true,
                    timeout.Token).WithCancellation(timeout.Token);
                return pane as WhatsNewWindowPane ?? throw new InvalidOperationException(
                    "The What's New window could not be created.");
            } catch (OperationCanceledException ex) when (
                timeout.IsCancellationRequested && !ct.IsCancellationRequested) {
                throw new TimeoutException(
                    "Visual Studio did not create the What's New window in time.", ex);
            }
        }

        private bool TryPreparePages(out string lightPath, out string darkPath,
            out string errorMessage)
        {
            lightPath = "";
            darkPath = "";
            errorMessage = "";

            var sourcePath = identity.PageTemplatePath;
            if (!File.Exists(sourcePath)) {
                errorMessage = $"What's New page not found: {sourcePath}";
                return false;
            }

            try {
                var outputDir = identity.DataDirectory;
                Directory.CreateDirectory(outputDir);

                lightPath = Path.Combine(outputDir, LightPageName);
                darkPath = Path.Combine(outputDir, DarkPageName);
                var template = File.ReadAllText(sourcePath);
                WriteIfChanged(lightPath, WhatsNewPage.Render(template, "light"));
                WriteIfChanged(darkPath, WhatsNewPage.Render(template, "dark"));
                return true;
            } catch (Exception ex) {
                errorMessage = $"Could not prepare What's New pages: {ex.Message}";
                return false;
            }
        }

        private static string GetThemePath(string lightPath, string darkPath)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var background = VSColorTheme.GetThemedColor(
                EnvironmentColors.ToolWindowBackgroundColorKey);
            return background.GetBrightness() < 0.5f ? darkPath : lightPath;
        }

        private static void WriteIfChanged(string path, string html)
        {
            if (!File.Exists(path) || File.ReadAllText(path) != html)
                File.WriteAllText(path, html, Encoding.UTF8);
        }
    }
}
