// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

using OleConstants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// Connects the Notifications tool window to an extension: the notification provider
    /// service, and the command through which the tool window invokes the actions of durable
    /// notifications.
    /// </summary>
    /// <remarks>
    /// The package registers the service with ProvideService and AddService for a type whose
    /// GUID is <see cref="NotificationIdentity.ProviderId"/>, and returns
    /// <see cref="CreateProviderService"/> from the callback.
    /// </remarks>
    internal sealed class ToolWindowNotificationHost : IOleCommandTarget, IDisposable
    {
        private readonly AsyncPackage package;
        private readonly NotificationIdentity identity;
        private readonly IExtensionLog log;
        private readonly CancellationTokenSource disposal = new CancellationTokenSource();
        private VsUserNotificationProvider? provider;
        private uint commandTargetCookie;

        public ToolWindowNotificationHost(AsyncPackage package, NotificationIdentity identity,
            IExtensionLog log)
        {
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            Notifications = new ToolWindowNotificationService(package, identity, log);
        }

        public ToolWindowNotificationService Notifications { get; }

        /// <summary>
        /// The notification provider service, or <c>null</c> if this Visual Studio lacks the
        /// internal interfaces.
        /// </summary>
        public object? CreateProviderService()
        {
            try {
                provider ??= new VsUserNotificationProvider(Notifications);
                return VsUserNotificationProviderAdapterFactory.Create(provider, log);
            } catch (Exception ex) {
                log.Error("Notifications: failed to create the notification provider.", ex);
                return null;
            }
        }

        /// <summary>
        /// Starts to receive the command of durable notification actions; call on startup, so
        /// that notifications from earlier sessions work.
        /// </summary>
        public async Task RegisterCommandTargetAsync(CancellationToken ct)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            if (await package.GetServiceAsync(typeof(SVsRegisterPriorityCommandTarget))
                is not IVsRegisterPriorityCommandTarget registry) {
                log.Warning("Notifications: the priority command target registry is not "
                    + "available; actions of tool window notifications do not work.");
                return;
            }

            ct.ThrowIfCancellationRequested();
            ErrorHandler.ThrowOnFailure(registry.RegisterPriorityCommandTarget(0, this,
                out commandTargetCookie));
            log.Verbose("Notifications: tool window action command registered: "
                + $"{identity.CommandSet:D}:{NotificationIdentity.InvokeActionCommandId}.");
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            disposal.Cancel();
            if (commandTargetCookie == 0)
                return;

            if (Package.GetGlobalService(typeof(SVsRegisterPriorityCommandTarget))
                is IVsRegisterPriorityCommandTarget registry) {
                ErrorHandler.ThrowOnFailure(
                    registry.UnregisterPriorityCommandTarget(commandTargetCookie));
            }
            commandTargetCookie = 0;
        }

        int IOleCommandTarget.QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds,
            IntPtr pCmdText)
        {
            if (!IsActionCommand(pguidCmdGroup, cCmds > 0 && prgCmds.Length > 0
                ? prgCmds[0].cmdID : 0)) {
                return (int)OleConstants.OLECMDERR_E_UNKNOWNGROUP;
            }

            prgCmds[0].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
            return VSConstants.S_OK;
        }

        int IOleCommandTarget.Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt,
            IntPtr pvaIn, IntPtr pvaOut)
        {
            if (!IsActionCommand(pguidCmdGroup, nCmdID))
                return (int)OleConstants.OLECMDERR_E_NOTSUPPORTED;

            var parameter = pvaIn == IntPtr.Zero
                ? null
                : Marshal.GetObjectForNativeVariant(pvaIn)?.ToString();
            log.Info("Notifications: tool window action command invoked"
                + (parameter == null ? " without a parameter." : "."));
            _ = package.JoinableTaskFactory.RunAsync(() =>
                Notifications.ExecuteCommandActionAsync(parameter, disposal.Token));
            return VSConstants.S_OK;
        }

        private bool IsActionCommand(Guid commandGroup, uint commandId) =>
            commandGroup == identity.CommandSet
            && commandId == NotificationIdentity.InvokeActionCommandId;
    }
}
