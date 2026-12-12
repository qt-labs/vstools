// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Qt.VisualStudio.Shared.WhatsNew
{
    /// <summary>
    /// The document tab that shows the What's New page in WebView2. Each extension derives its
    /// own window from it, with its own GUID, and registers that with ProvideToolWindow.
    /// </summary>
    public abstract class WhatsNewWindowPane : ToolWindowPane
    {
        private static readonly TimeSpan InitializationTimeout = TimeSpan.FromSeconds(10);
        private readonly CancellationTokenSource lifetime = new();
        private readonly Grid host = new();
        private WebView2CompositionControl? browser;
        private bool disposed;
        private Task? initialization;
        private Uri? page;
        private Action<string>? onPageLink;

        protected WhatsNewWindowPane(string caption) : base(null)
        {
            Caption = caption;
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

        /// <param name="dataDirectory">Holds the WebView2 profile.</param>
        /// <param name="pageLink">Gets the links the user follows away from the page.</param>
        internal async Task InitializeBrowserAsync(string dataDirectory, Action<string> pageLink,
            CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            if (disposed)
                throw new OperationCanceledException();
            onPageLink = pageLink;
            if (initialization is null || initialization.IsFaulted)
                initialization = InitializeCoreAsync(dataDirectory);
            await initialization.WithCancellation(ct);
        }

        private async Task InitializeCoreAsync(string dataDirectory)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(InitializationTimeout);
            // The HWND-backed control draws over Visual Studio auto-hide panes.
            var view = new WebView2CompositionControl();
            browser = view;
            try {
                host.Children.Add(view);
                var profile = Path.Combine(dataDirectory, "WebView2");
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
                onPageLink?.Invoke(e.Uri);
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            e.Handled = true;
            if (e.IsUserInitiated)
                onPageLink?.Invoke(e.Uri);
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
            try {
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
