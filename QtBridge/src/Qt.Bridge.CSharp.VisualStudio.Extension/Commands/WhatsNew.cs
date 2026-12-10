// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.IO;
using System.Text;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Qt.Bridge.CSharp.VisualStudio.Core;
using Qt.Bridge.CSharp.VisualStudio.Extension.Diagnostics;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Commands
{
    [VisualStudioContribution]
    internal sealed class WhatsNew : Command
    {
        private const string WhatsNewLightPath = "whatsnew-light.html";
        private const string WhatsNewDarkPath = "whatsnew-dark.html";
        private const string QtBridgesBlogUrl = "https://www.qt.io/blog/tag/qt-bridges";
        private static readonly TimeSpan ToolWindowCreationTimeout = TimeSpan.FromSeconds(10);

        private static WhatsNewWindow? _webViewWindow;

        public override CommandConfiguration CommandConfiguration =>
            new("%QtBridge.WhatsNew.DisplayName%")
            {
                Icon = new CommandIconConfiguration(ImageMoniker.KnownValues.Megaphone,
                    IconSettings.IconAndText)
            };

        public override async Task ExecuteCommandAsync(IClientContext ctx, CancellationToken ct) =>
            await OpenWhatsNewPageAsync(ct);

        internal static async Task<bool> OpenWhatsNewPageAsync(CancellationToken ct,
            bool automatic = false)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            try {
                if (!TryPrepareWhatsNewPages(out var lightPath, out var darkPath, out var errorMsg))
                    throw new InvalidOperationException(errorMsg);
                await OpenWebViewAsync(lightPath, darkPath, ct);
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                BridgeLog.Create().Warning($"Could not open What's New in WebView2: {ex}");
                if (automatic)
                    return false;
                await OpenQtBridgesBlogAsync(ct);
            }


            if (ExtensionPackage.Instance?.WhatsNewLifecycle is { } lifecycle)
                await lifecycle.AcknowledgeCurrentVersionAsync(ct);
            return true;
        }

        internal static async Task OpenQtBridgesBlogAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            VsShellUtilities.OpenSystemBrowser(QtBridgesBlogUrl);
        }

        internal static void RefreshOpenWhatsNewPageForThemeChange()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_webViewWindow is not { IsVisible: true } window
                || !TryPrepareWhatsNewPages(out var lightPath, out var darkPath, out _)) {
                return;
            }

            window.Navigate(GetThemePath(lightPath, darkPath));
        }

        internal static void HandlePageAction(string url)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return;
            if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) {
                VsShellUtilities.OpenSystemBrowser(uri.AbsoluteUri);
                return;
            }

            if (uri.Scheme != "qtbridge")
                return;

            switch (uri.Host) {
            case "create-project":
                if (Package.GetGlobalService(typeof(EnvDTE.DTE)) is EnvDTE.DTE dte)
                    dte.ExecuteCommand("File.NewProject");
                break;
            case "open-settings":
                VisualStudioVersion.OpenSettings();
                break;
            }
        }

        private static async Task OpenWebViewAsync(string lightPath, string darkPath,
            CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            var package = ExtensionPackage.Instance
                ?? throw new InvalidOperationException("The Qt Bridge package is unavailable.");
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
                ct, package.DisposalToken);
            var window = await FindWhatsNewWindowAsync(package, lifetime.Token);
            if (window.Frame is not IVsWindowFrame frame)
                throw new InvalidOperationException("The What's New window has no frame.");

            lifetime.Token.ThrowIfCancellationRequested();
            ErrorHandler.ThrowOnFailure(frame.Show());
            try {
                await window.InitializeBrowserAsync(lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                window.Navigate(GetThemePath(lightPath, darkPath));
                _webViewWindow = window;
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                frame.Hide();
                throw;
            }
        }
        private static async Task<WhatsNewWindow> FindWhatsNewWindowAsync(
            AsyncPackage package, CancellationToken ct)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ToolWindowCreationTimeout);
            try {
                var pane = await package.FindToolWindowAsync(typeof(WhatsNewWindow), 0, true,
                    timeout.Token).WithCancellation(timeout.Token);
                return pane as WhatsNewWindow ?? throw new InvalidOperationException(
                    "The What's New window could not be created.");
            } catch (OperationCanceledException ex) when (
                timeout.IsCancellationRequested && !ct.IsCancellationRequested) {
                throw new TimeoutException(
                    "Visual Studio did not create the What's New window in time.", ex);
            }
        }


        private static bool TryPrepareWhatsNewPages(
            out string lightPath,
            out string darkPath,
            out string errorMessage)
        {
            lightPath = "";
            darkPath = "";
            errorMessage = "";

            var assemblyDir = ExtensionAssemblyInfo.GetLocation();
            var sourcePath = Path.Combine(assemblyDir, "Resources", "WhatsNew", "whatsnew.html");

            if (!File.Exists(sourcePath)) {
                errorMessage = $"What's New page not found: {sourcePath}";
                return false;
            }

            try {
                var outputDir = QtBridgeUserDataPaths.WhatsNewDirectory;
                Directory.CreateDirectory(outputDir);

                lightPath = Path.Combine(outputDir, WhatsNewLightPath);
                darkPath = Path.Combine(outputDir, WhatsNewDarkPath);
                var template = File.ReadAllText(sourcePath);
                WriteThemeIfChanged(lightPath, template, "light");
                WriteThemeIfChanged(darkPath, template, "dark");
                return true;
            } catch (Exception ex) {
                errorMessage = $"Could not prepare What's New pages: {ex.Message}";
                return false;
            }
        }

        private static string GetThemePath(string lightPath, string darkPath)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return VisualStudioVersion.IsDarkTheme() ? darkPath : lightPath;
        }

        private static void WriteThemeIfChanged(string path, string template, string theme)
        {
            var html = template.Replace("data-theme=\"THEME\"", $"data-theme=\"{theme}\"");
            if (!File.Exists(path) || File.ReadAllText(path) != html)
                File.WriteAllText(path, html, Encoding.UTF8);
        }
    }
}
