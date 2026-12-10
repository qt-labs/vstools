// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Qt.Bridge.CSharp.VisualStudio.Core;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Commands
{
    [Guid("DA18C692-4456-49E4-AD80-CC32C76BEDFD")]
    public sealed class WhatsNewWindow : ToolWindowPane
    {
        private static readonly TimeSpan InitializationTimeout = TimeSpan.FromSeconds(10);
        private readonly CancellationTokenSource lifetime = new();
        private readonly Grid host = new();
        private WebView2CompositionControl? browser;
        private bool disposed;
        private Task? initialization;
        private Uri? page;

        public WhatsNewWindow() : base(null)
        {
            Caption = "Qt Bridge for C# | What's New";
            Content = host;
        }

        internal bool IsVisible
        {
            get
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return Frame is IVsWindowFrame frame && frame.IsVisible() == VSConstants.S_OK;
            }
        }

        internal async Task InitializeBrowserAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            if (disposed)
                throw new OperationCanceledException();
            if (initialization is null || initialization.IsFaulted)
                initialization = InitializeCoreAsync();
            await initialization.WithCancellation(ct);
        }

        private async Task InitializeCoreAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(InitializationTimeout);
            // The HWND-backed control draws over Visual Studio auto-hide panes.
            var view = new WebView2CompositionControl();
            browser = view;
            try {
                host.Children.Add(view);
                var profile = Path.Combine(QtBridgeUserDataPaths.WhatsNewDirectory, "WebView2");
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile)
                    .WithCancellation(timeout.Token);
                await view.EnsureCoreWebView2Async(environment).WithCancellation(timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();

                var core = view.CoreWebView2;
                core.Settings.IsScriptEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += OnNewWindowRequested;
            } catch (OperationCanceledException ex) when (
                timeout.IsCancellationRequested && !disposed) {
                ReleaseBrowser();
                throw new TimeoutException("WebView2 did not initialize within ten seconds.", ex);
            } catch {
                ReleaseBrowser();
                throw;
            }
        }

        internal void Navigate(string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            page = new Uri(path);
            browser?.CoreWebView2?.Navigate(page.AbsoluteUri);
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (page != null && Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)
                && uri.IsFile && uri.GetLeftPart(UriPartial.Query) == page.AbsoluteUri) {
                return;
            }

            e.Cancel = true;
            if (e.IsUserInitiated)
                WhatsNew.HandlePageAction(e.Uri);
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            e.Handled = true;
            if (e.IsUserInitiated)
                WhatsNew.HandlePageAction(e.Uri);
        }

        private void ReleaseBrowser()
        {
            var view = browser;
            browser = null;
            if (view == null)
                return;
            host.Children.Remove(view);
            view.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (!disposing || disposed)
                    return;

                disposed = true;
                lifetime.Cancel();
                ReleaseBrowser();
                lifetime.Dispose();
            } finally {
                base.Dispose(disposing);
            }
        }
    }
}
