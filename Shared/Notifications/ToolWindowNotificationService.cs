// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// Posts notifications to the Visual Studio Notifications tool window. Durable notifications
    /// are stored by Visual Studio and may still be clickable after restart, so their actions must
    /// be registered independently of the notification instance.
    /// </summary>
    internal interface IToolWindowNotificationService
    {
        /// <summary>
        /// Registers a durable action that may be referenced by <see cref="ShowAsync"/>.
        /// Register durable actions during startup so persisted notifications can invoke
        /// them even when the notification was created in an earlier Visual Studio session.
        /// </summary>
        void RegisterDurableAction(NotificationAction action);

        /// <summary>
        /// Shows a durable notification in the Visual Studio Notifications tool window.
        /// Every action must have a non-empty <see cref="NotificationAction.ActionId"/>
        /// and must already have been registered with <see cref="RegisterDurableAction"/>.
        /// With a <paramref name="notificationId"/>, the notification replaces an earlier one
        /// with the same id, also one stored in an earlier session.
        /// </summary>
        Task<Guid?> ShowAsync(string title, string description,
            IReadOnlyList<NotificationAction>? actions, CancellationToken ct,
            Guid? notificationId = null);

        /// <summary>
        /// Shows a transient notification backed by in-memory callbacks for the current session.
        /// Use this when the notification does not need to survive a Visual Studio restart.
        /// </summary>
        Task<Guid?> ShowTransientAsync(string title, string description,
            ToolWindowNotificationHandlers? handlers, CancellationToken ct);

        /// <summary>
        /// Dismisses a notification from the Visual Studio Notifications tool window.
        /// For transient notifications, this also removes the in-memory callback handlers
        /// associated with the notification id.
        /// </summary>
        Task DismissAsync(Guid notificationId, CancellationToken ct);
    }

    /// <inheritdoc cref="IToolWindowNotificationService"/>
    /// <remarks>
    /// Visual Studio offers no public API for the tool window: the service uses
    /// Microsoft.Internal.VisualStudio.UserNotifications by reflection and logs a warning
    /// where it is missing.
    /// </remarks>
    internal sealed partial class ToolWindowNotificationService : IToolWindowNotificationService
    {
        private readonly AsyncPackage package;
        private readonly NotificationIdentity identity;
        private readonly IExtensionLog log;

        private readonly Dictionary<Guid, ToolWindowNotificationHandlers> transientHandlers =
            new Dictionary<Guid, ToolWindowNotificationHandlers>();
        private readonly Dictionary<string, NotificationAction> commandActions =
            new Dictionary<string, NotificationAction>(StringComparer.Ordinal);

        private readonly object syncLock = new object();

        public ToolWindowNotificationService(AsyncPackage package, NotificationIdentity identity,
            IExtensionLog log)
        {
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        internal NotificationIdentity Identity => identity;

        public async Task<Guid?> ShowAsync(string title, string description,
            IReadOnlyList<NotificationAction>? actions, CancellationToken ct,
            Guid? notificationId = null)
        {
            var notificationManager = await GetNotificationManagerAsync(ct);
            if (notificationManager == null)
                return null;

            ValidateDurableActions(actions);
            var id = notificationId ?? Guid.NewGuid();
            if (notificationId != null)
                RemoveNotifications(notificationManager, id);
            try {
                var notification = TryAddNotification(notificationManager, id, title,
                    description, actions);

                log.Info("Notifications: tool window notification posted: "
                    + $"{GetNotificationIdentifier(notification) ?? id.ToString("D")}");
                return id;
            } catch (Exception ex) {
                log.Warning("Notifications: failed to post a tool window notification: "
                    + ex.Message);
                return null;
            }
        }

        public async Task<Guid?> ShowTransientAsync(string title, string description,
            ToolWindowNotificationHandlers? handlers, CancellationToken ct)
        {
            var notificationManager = await GetNotificationManagerAsync(ct);
            if (notificationManager == null)
                return null;

            var notificationId = Guid.NewGuid();
            if (handlers != null) {
                lock (syncLock)
                    transientHandlers[notificationId] = handlers;
            }

            try {
                var notification = AddTransientNotification(notificationManager, notificationId,
                    title, description);

                log.Info("Notifications: transient tool window notification posted: "
                    + $"{GetNotificationIdentifier(notification) ?? notificationId.ToString("D")}");
                return notificationId;
            } catch (Exception ex) {
                RemoveTransientHandlers(notificationId);
                log.Warning("Notifications: failed to post a transient tool window "
                    + $"notification: {ex.Message}");
                return null;
            }
        }

        private object TryAddNotification(object notificationManager, Guid notificationId,
            string title, string description, IReadOnlyList<NotificationAction>? actions)
        {
            if (VsCommandNotificationApi.TryCreate() is not { } api) {
                throw new InvalidOperationException("Visual Studio command-backed tool window "
                    + "notification creation is not available.");
            }

            return api.CreateAndAdd(notificationManager, identity, notificationId, title,
                description, actions);
        }

        private object AddTransientNotification(object notificationManager, Guid notificationId,
            string title, string description)
        {
            var notification = InvokeInstanceMethod(notificationManager, "AddNotification",
                identity.ProviderId, notificationId, title, description,
                notificationId.ToString("D"), true);
            if (notification == null) {
                throw new InvalidOperationException("Visual Studio did not accept the transient "
                    + "notification.");
            }
            return notification;
        }

        public void RegisterDurableAction(NotificationAction action)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            var actionId = action.ActionId;
            if (actionId == null || string.IsNullOrWhiteSpace(actionId)) {
                throw new ArgumentException(
                    "Durable tool window notification actions must provide a non-empty action id.",
                    nameof(action));
            }

            lock (syncLock) {
                if (commandActions.ContainsKey(actionId)) {
                    throw new InvalidOperationException("A tool window notification action with "
                        + $"id '{actionId}' is already registered.");
                }
                commandActions[actionId] = action;
            }
        }

        public Task DismissAsync(Guid notificationId, CancellationToken ct)
        {
            RemoveTransientHandlers(notificationId);
            return RemoveNotificationAsync(notificationId, ct);
        }

        internal async Task<bool> ExecuteCommandActionAsync(string? commandParameter,
            CancellationToken ct)
        {
            if (!NotificationCommandParameter.TryParse(commandParameter, out var notificationId,
                out var actionId)) {
                log.Warning("Notifications: invalid tool window notification command parameter.");
                return false;
            }

            log.Info("Notifications: tool window notification command invoked: "
                + $"{notificationId:D}, {actionId}");

            var action = GetNotificationCommandAction(actionId);
            if (action == null) {
                log.Warning("Notifications: no command action registered for notification "
                    + $"{notificationId:D}, {actionId}");
                return false;
            }

            try {
                await action.ExecuteAsync(ct);
                return true;
            } catch (Exception ex) {
                log.Warning("Notifications: notification command action failed: " + ex.Message);
                return false;
            }
        }

        internal Task RefreshAsync(uint lcid)
        {
            log.Verbose($"Notifications: tool window notification provider refresh requested: "
                + $"{lcid}");
            return Task.CompletedTask;
        }

        internal Task<bool> OnNotificationClickedAsync(Guid notificationId)
        {
            var handlers = GetTransientHandlers(notificationId);
            if (handlers?.OnClick != null)
                return ExecuteTransientClickAsync(notificationId, handlers.OnClick);

            log.Verbose($"Notifications: tool window notification clicked: {notificationId:D}");
            return Task.FromResult(true);
        }

        private async Task<bool> ExecuteTransientClickAsync(Guid notificationId,
            Func<CancellationToken, Task> callback)
        {
            log.Verbose($"Notifications: tool window notification clicked: {notificationId:D}");

            try {
                await callback(CancellationToken.None);
                RemoveTransientHandlers(notificationId);
                return true;
            } catch (Exception ex) {
                log.Warning("Notifications: transient notification click action failed: "
                    + ex.Message);
                return false;
            }
        }

        internal Task<bool> OnNotificationDismissedAsync(Guid notificationId)
        {
            log.Verbose($"Notifications: tool window notification dismissed: {notificationId:D}");
            return ExecuteTransientLifecycleAsync(notificationId, handlers => handlers.OnDismiss,
                "dismiss");
        }

        internal Task<bool> OnNotificationExpiredAsync(Guid notificationId)
        {
            log.Verbose($"Notifications: tool window notification expired: {notificationId:D}");
            return ExecuteTransientLifecycleAsync(notificationId, handlers => handlers.OnExpire,
                "expire");
        }

        private async Task<object?> GetNotificationManagerAsync(CancellationToken ct)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            var vsSvs = Package.GetGlobalService(typeof(SVsUserNotificationServiceInternalInterop));
            if (vsSvs == null) {
                log.Warning("Notifications: the Visual Studio user notification service was not "
                    + "found.");
                return null;
            }

            try {
                var managerTask = InvokeInstanceMethod(vsSvs, "GetNotificationManagerAsync");
                if (managerTask is not Task task) {
                    log.Warning("Notifications: GetNotificationManagerAsync did not return a "
                        + "Task.");
                    return null;
                }

                await task;
                var resultProperty = managerTask.GetType().GetProperty("Result");
                var notificationManager = resultProperty?.GetValue(managerTask);
                if (notificationManager != null)
                    return notificationManager;
                log.Warning("Notifications: Visual Studio returned no user notification manager.");
                return null;
            } catch (Exception ex) {
                log.Warning("Notifications: failed to get the Visual Studio user notification "
                    + $"manager: {ex.Message}");
                return null;
            }
        }

        private static object? InvokeInstanceMethod(object instance, string methodName,
            params object?[] arguments)
        {
            return instance.GetType().InvokeMember(methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.InvokeMethod,
                binder: null, target: instance, args: arguments);
        }

        private static string? GetNotificationIdentifier(object? notification)
        {
            return notification?.GetType().GetProperty("Identifier")?.GetValue(notification)
                ?.ToString();
        }

        private NotificationAction? GetNotificationCommandAction(string actionId)
        {
            lock (syncLock) {
                commandActions.TryGetValue(actionId, out var registeredAction);
                return registeredAction;
            }
        }

        private void ValidateDurableActions(IReadOnlyList<NotificationAction>? actions)
        {
            if (actions == null || actions.Count == 0)
                return;

            lock (syncLock) {
                foreach (var action in actions) {
                    var actionId = action.ActionId;
                    if (actionId == null || string.IsNullOrWhiteSpace(actionId)) {
                        throw new InvalidOperationException("Durable tool window notification "
                            + "actions must provide a non-empty action id.");
                    }
                    if (!commandActions.ContainsKey(actionId)) {
                        throw new InvalidOperationException("Durable tool window notification "
                            + "actions must be registered before showing the notification. "
                            + $"Missing action id: {actionId}");
                    }
                }
            }
        }

        private ToolWindowNotificationHandlers? GetTransientHandlers(Guid notificationId)
        {
            lock (syncLock) {
                transientHandlers.TryGetValue(notificationId, out var handlers);
                return handlers;
            }
        }

        private Task<bool> ExecuteTransientLifecycleAsync(Guid notificationId,
            Func<ToolWindowNotificationHandlers, Func<CancellationToken, Task>?> selector,
            string eventName)
        {
            var handlers = RemoveTransientHandlers(notificationId);
            var callback = handlers == null ? null : selector(handlers);
            if (callback == null)
                return Task.FromResult(true);

            return InvokeTransientLifecycleAsync(callback, eventName);
        }

        private async Task<bool> InvokeTransientLifecycleAsync(
            Func<CancellationToken, Task> callback, string eventName)
        {
            try {
                await callback(CancellationToken.None);
                return true;
            } catch (Exception ex) {
                log.Warning($"Notifications: transient notification {eventName} callback "
                    + $"failed: {ex.Message}");
                return false;
            }
        }

        private ToolWindowNotificationHandlers? RemoveTransientHandlers(Guid notificationId)
        {
            if (notificationId == Guid.Empty)
                return null;

            lock (syncLock) {
                if (!transientHandlers.TryGetValue(notificationId, out var handlers))
                    return null;
                transientHandlers.Remove(notificationId);
                return handlers;
            }
        }

        private async Task RemoveNotificationAsync(Guid notificationId, CancellationToken ct)
        {
            if (notificationId == Guid.Empty)
                return;

            var notificationManager = await GetNotificationManagerAsync(ct);
            if (notificationManager != null)
                RemoveNotifications(notificationManager, notificationId);
        }

        private void RemoveNotifications(object notificationManager, Guid notificationId)
        {
            try {
                var obj = InvokeInstanceMethod(notificationManager, "GetNotifications",
                    identity.ProviderId, notificationId);
                if (obj is not IEnumerable notifications)
                    return;

                var found = new List<object>();
                foreach (var notification in notifications)
                    found.Add(notification);
                foreach (var notification in found)
                    InvokeInstanceMethod(notificationManager, "RemoveNotification", notification);
            } catch (Exception ex) {
                log.Warning("Notifications: failed to remove a tool window notification: "
                    + ex.Message);
            }
        }
    }
}
