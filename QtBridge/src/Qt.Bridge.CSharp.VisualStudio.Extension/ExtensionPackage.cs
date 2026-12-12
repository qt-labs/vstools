// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Qt.Bridge.CSharp.VisualStudio.Extension.Diagnostics;
using Qt.Bridge.CSharp.VisualStudio.Extension.Notifications;
using Qt.Bridge.CSharp.VisualStudio.Extension.Settings;
using Qt.Bridge.CSharp.VisualStudio.Extension.Settings.Logging;
using Qt.Bridge.CSharp.VisualStudio.Extension.Settings.Notifications;
using Qt.Bridge.CSharp.VisualStudio.Extension.Settings.QmlLanguageServer;
using Qt.Bridge.CSharp.VisualStudio.Extension.WhatsNew;

using Task = System.Threading.Tasks.Task;

namespace Qt.Bridge.CSharp.VisualStudio.Extension
{
    [Guid(PackageGuidString)]
    [ProvideToolWindow(typeof(Commands.WhatsNewWindow), Transient = true,
        Style = VsDockStyle.MDI, DocumentLikeTool = true)]
    [ProvideOptionPage(typeof(QmlLanguageServerOptionsPage), "Qt Bridge for C#",
        "QML Language Server", 0, 0, true, SupportsProfiles = true,
        IsInUnifiedSettings = true)]
    [ProvideOptionPage(typeof(NotificationOptionsPage), "Qt Bridge for C#",
        "Notifications", 0, 0, true, SupportsProfiles = false,
        IsInUnifiedSettings = true)]
    [ProvideOptionPage(typeof(LoggingOptionsPage), "Qt Bridge for C#",
        "Output and Logs", 0, 0, true, SupportsProfiles = false,
        IsInUnifiedSettings = true)]
    [ProvideService(typeof(IQmlBuildNotificationSettingsService), IsCacheable = true)]
    [ProvideService(typeof(IBridgeLogSettingsService), IsCacheable = true)]
    [ProvideService(typeof(BridgeNotificationProvider), IsCacheable = true)]
    [ProvideSettingsManifest(PackageRelativeManifestFile = "QtBridge.registration.json")]
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string,
        PackageAutoLoadFlags.BackgroundLoad)]
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    public sealed class ExtensionPackage : AsyncPackage
    {
        internal const string PackageGuidString = "D4E5F6A7-B8C9-4D2E-8F1A-3B5C7D9E1F2A";

        internal static QmlLanguageServerOptionsPage? QmlLanguageServerPage { get; private set; }

        public static ExtensionPackage? Instance { get; private set; }

        private ToolWindowNotificationHost? toolWindowNotificationHost;
        internal IToolWindowNotificationService? ToolWindowNotifications =>
            toolWindowNotificationHost?.Notifications;
        private WhatsNewService? whatsNew;

        protected override async Task InitializeAsync(
            CancellationToken cancellationToken,
            IProgress<ServiceProgressData> progress)
        {
            Instance = this;
            toolWindowNotificationHost = new ToolWindowNotificationHost(this,
                BridgeNotificationProvider.Identity, BridgeLog.Create());
            AddService(typeof(IQmlBuildNotificationSettingsService),
                CreateQmlBuildNotificationExternalSettingsServiceAsync,
                promote: true);
            AddService(typeof(BridgeNotificationProvider),
                (_, _, _) => Task.FromResult(toolWindowNotificationHost.CreateProviderService()),
                promote: true);
            AddService(typeof(IBridgeLogSettingsService),
                (_, _, _) => Task.FromResult<object?>(new BridgeLogSettingsService(this)),
                promote: true);
            await base.InitializeAsync(cancellationToken, progress);
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            BridgeLogSettings.Apply(BridgeLogSettings.Read(this));

            QmlLanguageServerPage = (QmlLanguageServerOptionsPage)GetDialogPage(
                typeof(QmlLanguageServerOptionsPage));
            VSColorTheme.ThemeChanged += OnVsThemeChanged;
            QueueStartupNotifications(toolWindowNotificationHost);
        }

        protected override void Dispose(bool disposing)
        {
#pragma warning disable VSTHRD104
            if (disposing)
                JoinableTaskFactory.Run(DisposeAsync);
#pragma warning restore VSTHRD104

            base.Dispose(disposing);
        }

        private async Task DisposeAsync()
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync();
            toolWindowNotificationHost?.Dispose();
            VSColorTheme.ThemeChanged -= OnVsThemeChanged;
        }

        private void QueueStartupNotifications(ToolWindowNotificationHost host)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            // The package load must complete independently of notification UI and shell services.
#pragma warning disable VSTHRD001 // Post after package initialization instead of switching inline.
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() =>
                {
                    if (DisposalToken.IsCancellationRequested)
                        return;

                    _ = JoinableTaskFactory.RunAsync(async () =>
                    {
                        try {
                            await host.RegisterCommandTargetAsync(DisposalToken);
                            await InitializeWhatsNewLifecycleAsync(DisposalToken);
                        } catch (OperationCanceledException) when (DisposalToken.IsCancellationRequested) {
                        } catch (Exception ex) {
                            BridgeLog.Create().Error("Could not initialize startup notifications.", ex);
                        }
                    });
                }));
#pragma warning restore VSTHRD001
        }

        private async Task InitializeWhatsNewLifecycleAsync(CancellationToken cancellationToken)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            await GetWhatsNew().InitializeAsync(cancellationToken);
        }

        internal WhatsNewService GetWhatsNew()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (whatsNew != null)
                return whatsNew;

            var log = BridgeLog.Create();
            return whatsNew = new WhatsNewService(
                this,
                typeof(Commands.WhatsNewWindow),
                BridgeWhatsNew.CreateIdentity(),
                new SettingsStore(this),
                new ToastNotificationService(new InfoBarNotificationService(log), log),
                ToolWindowNotifications,
                log);
        }

        private Task<object?> CreateQmlBuildNotificationExternalSettingsServiceAsync(
            IAsyncServiceContainer container,
            CancellationToken cancellationToken,
            Type serviceType)
        {
            var settings = new QmlBuildNotificationSettings(BridgeLog.Create());
            return Task.FromResult<object?>(new QmlBuildNotificationSettingsService(this, settings));
        }

        private void OnVsThemeChanged(ThemeChangedEventArgs e)
        {
            _ = JoinableTaskFactory.RunAsync(async delegate
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
                whatsNew?.RefreshForThemeChange();
            });
        }
    }
}
