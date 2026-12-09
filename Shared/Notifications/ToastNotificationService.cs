// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;

namespace Qt.VisualStudio.Shared.Notifications
{
    internal interface IToastNotificationService
    {
        Task ShowAsync(
            string title,
            string detail,
            CancellationToken ct,
            NotificationAction? primary = null,
            NotificationAction? secondary = null,
            Func<ToastCloseReason, CancellationToken, Task>? onClosed = null,
            bool waitForMainWindow = true);
    }

    /// <summary>
    /// Shows a toast in the lower right corner of the Visual Studio main window, or an InfoBar
    /// if the main window is not ready.
    /// </summary>
    internal sealed class ToastNotificationService : IToastNotificationService
    {
        private static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(5);
        private readonly IInfoBarNotificationService infoBarNotificationService;
        private readonly IExtensionLog log;

        public ToastNotificationService(IInfoBarNotificationService infoBarService,
            IExtensionLog log)
        {
            infoBarNotificationService = infoBarService
                ?? throw new ArgumentNullException(nameof(infoBarService));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public async Task ShowAsync(
            string title,
            string detail,
            CancellationToken ct,
            NotificationAction? primary = null,
            NotificationAction? secondary = null,
            Func<ToastCloseReason, CancellationToken, Task>? onClosed = null,
            bool waitForMainWindow = true)
        {
            if (await TryShowToastAsync(title, detail, ct, primary, secondary, onClosed,
                waitForMainWindow)) {
                return;
            }

            ct.ThrowIfCancellationRequested();
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            if (!waitForMainWindow && !ToastWindow.IsMainWindowReady())
                return;

            var message = string.IsNullOrEmpty(detail) ? title : $"{title}  {detail}";
            var actions = new[] { primary, secondary }.OfType<NotificationAction>().ToArray();
            await infoBarNotificationService.ShowInfoAsync(title, message, actions, ct);
        }

        private async Task<bool> TryShowToastAsync(
            string title,
            string detail,
            CancellationToken ct,
            NotificationAction? primary,
            NotificationAction? secondary,
            Func<ToastCloseReason, CancellationToken, Task>? onClosed,
            bool waitForMainWindow)
        {
            try {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
                return await ToastWindow.TryShowAsync(title, detail, primary, secondary, onClosed,
                    ToastDuration, log, ct, waitForMainWindow);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                throw;
            } catch (Exception ex) {
                log.Warning($"Notifications: toast failed: {ex.Message}");
                return false;
            }
        }
    }
}
