// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;

using static System.Diagnostics.Process;

namespace QtVsTools.Arm64
{

    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuidString)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string,
        PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class Arm64Package : AsyncPackage
    {
        public const string PackageGuidString = "af5925a1-2ba9-4ed1-b78b-3d1a7ab54983";
        private static readonly Guid CommandSet = new("250475de-2ee5-43fe-bc69-d909fe69ef65");
        private const int InstallUnifiedPackageId = 0x0100;

        // QtVsToolsPackage, which only the unified package contains.
        private static readonly Guid UnifiedPackage = new("15021976-647e-4876-9040-2507afde45d2");
        private static readonly HttpClient Http = new();

        private const string MarketplacePage = "https://marketplace.visualstudio.com/items"
            + "?itemName=TheQtCompany.QtVisualStudioTools2022";
        private const string Download = "https://marketplace.visualstudio.com/_apis/public/gallery"
            + "/publishers/TheQtCompany/vsextensions/QtVisualStudioTools2022/latest/vspackage";

        protected override async Task InitializeAsync(CancellationToken cancellationToken,
            IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            if (await GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService menu) {
                // Shows the download unified package menu item.
                var install = new OleMenuCommand((_, _) => StartInstall(),
                    new CommandID(CommandSet, InstallUnifiedPackageId));
                install.BeforeQueryStatus += (_, _) =>
                    install.Visible = !IsUnifiedPackageInstalled();
                menu.AddCommand(install);

                // Shows the version, like the menu of the unified package; it does nothing.
                var version = new OleMenuCommand((_, _) => { }, new CommandID(CommandSet, 0x0101));
                version.BeforeQueryStatus += (_, _) =>
                {
                    version.Visible = !IsUnifiedPackageInstalled();
                    version.Enabled = false;
                };
                menu.AddCommand(version);
            }

            if (!IsUnifiedPackageInstalled())
                await ShowInfoBarAsync(cancellationToken);
        }

        private bool IsUnifiedPackageInstalled()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var package = UnifiedPackage;
            return GetService(typeof(SVsShell)) is IVsShell shell
                && ErrorHandler.Succeeded(shell.IsPackageInstalled(ref package, out var installed))
                && installed != 0;
        }

        private async Task ShowInfoBarAsync(CancellationToken cancellationToken)
        {
            if (await GetServiceAsync(typeof(SVsShell)) is not IVsShell shell)
                return;
            if (await GetServiceAsync(typeof(SVsInfoBarUIFactory)) is not IVsInfoBarUIFactory info)
                return;

            while (!cancellationToken.IsCancellationRequested) {
                await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
                if (ErrorHandler.Succeeded(shell.GetProperty(
                        (int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost, out var value))
                    && value is IVsInfoBarHost host) {
                    var model = new InfoBarModel(
                        [
                            new InfoBarTextSpan("Qt Visual Studio Tools", bold: true),
                            new InfoBarTextSpan(" — now comes as one unified package for x64 "
                                + "and ARM64. The ARM64 package installed here no longer "
                                + "provides Qt Visual Studio Tools; install the unified package "
                                + "to continue.")
                        ],
                        [
                            new InfoBarHyperlink("Install now", Action.Install),
                            new InfoBarHyperlink("Open Marketplace", Action.OpenMarketplace)
                        ],
                        KnownMonikers.StatusWarning);
                    var infoBar = info.CreateInfoBar(model);
                    infoBar.Advise(new InfoBarEvents(this), out _);
                    host.AddInfoBar(infoBar);
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }

        private enum Action { Install, OpenMarketplace }

        private sealed class InfoBarEvents(Arm64Package package) : IVsInfoBarUIEvents
        {
            public void OnClosed(IVsInfoBarUIElement infoBarUiElement)
            { }

            public void OnActionItemClicked(IVsInfoBarUIElement infoBarUiElement,
                IVsInfoBarActionItem actionItem)
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (actionItem.ActionContext is Action.Install)
                    package.StartInstall();
                else
                    OpenMarketplace();
            }
        }

        private void StartInstall()
        {
            _ = JoinableTaskFactory.RunAsync(async () =>
            {
                try {
                    await DownloadAndInstallUnifiedPackageAsync(DisposalToken);
                } catch (Exception exception) when (exception is not OperationCanceledException) {
                    await JoinableTaskFactory.SwitchToMainThreadAsync();
                    VsShellUtilities.ShowMessageBox(this,
                        "The unified package of Qt Visual Studio Tools could not be downloaded "
                        + $"or installed ({exception.Message}). The Marketplace page opens "
                        + "instead.", "Qt Visual Studio Tools", OLEMSGICON.OLEMSGICON_WARNING,
                        OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                    OpenMarketplace();
                }
            });
        }

        private async Task DownloadAndInstallUnifiedPackageAsync(CancellationToken ct)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            if (await GetServiceAsync(typeof(SVsShell)) is not IVsShell shell
                || ErrorHandler.Failed(shell.GetProperty(
                    (int)__VSSPROPID.VSSPROPID_InstallDirectory, out var value))
                || value is not string installDirectory) {
                throw new InvalidOperationException("The Visual Studio folder is unknown.");
            }
            var installer = Path.Combine(installDirectory, "VSIXInstaller.exe");
            var vsix = Path.Combine(Path.GetTempPath(), "QtVsTools.vsix");

            var statusBar = await GetServiceAsync(typeof(SVsStatusbar)) as IVsStatusbar;
            if (statusBar != null) {
                statusBar.IsFrozen(out var frozen);
                if (frozen != 0)
                    statusBar.FreezeOutput(0);
                statusBar.SetText("Downloading Qt Visual Studio Tools...");
                statusBar.FreezeOutput(1);
            }
            try {
                await TaskScheduler.Default;
                using var response = await Http.GetAsync(Download, ct);
                response.EnsureSuccessStatusCode();
                using var file = File.Create(vsix);
                await response.Content.CopyToAsync(file);
            } finally {
                await JoinableTaskFactory.SwitchToMainThreadAsync(CancellationToken.None);
                if (statusBar != null) {
                    statusBar.FreezeOutput(0);
                    statusBar.Clear();
                }
            }

            Start(new ProcessStartInfo(installer, $"\"{vsix}\"") { UseShellExecute = false });
        }

        private static void OpenMarketplace() =>
            Start(new ProcessStartInfo(MarketplacePage) { UseShellExecute = true });
    }
}
