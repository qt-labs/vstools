// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Qt.VisualStudio.Shared.Notifications
{
    internal sealed partial class ToastWindow
    {
        private const double RightMargin = 28;
        private const double BottomMargin = 44;
        private static readonly TimeSpan MainWindowWaitTimeout = TimeSpan.FromSeconds(2);
        private static readonly Duration AnimationDuration =
            new Duration(TimeSpan.FromMilliseconds(250));
        private static readonly Duration FadeInDuration =
            new Duration(TimeSpan.FromMilliseconds(200));

        private readonly DispatcherTimer dismissTimer;
        private readonly IExtensionLog extensionLog;
        private readonly Func<ToastCloseReason, CancellationToken, Task>? onClosed;
        private bool closing;
        private ToastCloseReason closeReason = ToastCloseReason.Dismissed;

        // Stored so they can be unsubscribed when the toast closes.
        private Window? ownerWindow;
        private EventHandler? ownerLocationChangedHandler;
        private SizeChangedEventHandler? ownerSizeChangedHandler;
        private DispatcherTimer? locationChangeDebounce;

        public ToastWindow(
            string title,
            string detail,
            NotificationAction? primaryAction,
            NotificationAction? secondaryAction,
            Func<ToastCloseReason, CancellationToken, Task>? onClosedFunc,
            TimeSpan displayDuration,
            IExtensionLog log)
        {
            extensionLog = log ?? throw new ArgumentNullException(nameof(log));
            onClosed = onClosedFunc;

            InitializeComponent();

            TitleText.Text = title;
            DetailText.Text = detail;
            DetailText.Visibility = string.IsNullOrEmpty(detail)
                ? Visibility.Collapsed
                : Visibility.Visible;

            BuildActionButtons(primaryAction, secondaryAction);

            dismissTimer = new DispatcherTimer { Interval = displayDuration };
            dismissTimer.Tick += (_, _) =>
            {
                closeReason = ToastCloseReason.TimedOut;
                BeginCloseAnimation();
            };

            Loaded += OnLoaded;
            SizeChanged += OnWindowSizeChanged;
            Closed += OnClosed;
            MouseEnter += (_, _) => dismissTimer.Stop();
            MouseLeave += (_, _) =>
            {
                if (!closing)
                    dismissTimer.Start();
            };
        }

        public static async Task<bool> TryShowAsync(
            string title,
            string detail,
            NotificationAction? primaryAction,
            NotificationAction? secondaryAction,
            Func<ToastCloseReason, CancellationToken, Task>? onClosed,
            TimeSpan displayDuration,
            IExtensionLog log,
            CancellationToken ct,
            bool waitForMainWindow)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            if (!waitForMainWindow && !IsMainWindowReady())
                return false;

            var owner = GetVisibleVsMainWindow();
            if (owner == null && waitForMainWindow) {
                await WaitForMainWindowVisibleAsync(ct);
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
                owner = GetVisibleVsMainWindow();
            }

            if (owner == null) {
                log.Warning("Toast notification skipped: Visual Studio main window was not ready.");
                return false;
            }

            var toast = new ToastWindow(title, detail, primaryAction, secondaryAction, onClosed,
                displayDuration, log);
            toast.AttachToOwner(owner);
            toast.Show();
            log.Verbose($"Notifications: toast shown: {title}");
            return true;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            PositionWindow();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, FadeInDuration));
            dismissTimer.Start();
        }

        private void OnClosed(object? sender, EventArgs e)
        {
            dismissTimer.Stop();

            locationChangeDebounce?.Stop();
            locationChangeDebounce = null;

            if (ownerWindow == null)
                return;

            if (ownerLocationChangedHandler != null)
                ownerWindow.LocationChanged -= ownerLocationChangedHandler;
            if (ownerSizeChangedHandler != null)
                ownerWindow.SizeChanged -= ownerSizeChangedHandler;
            ownerWindow = null;

            if (onClosed != null)
                _ = NotifyClosedAsync(closeReason);
        }

        private void AttachToOwner(Window owner)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var hwnd = new WindowInteropHelper(owner).Handle;
            if (!NativeMethods.IsWindow(hwnd))
                return;

            new WindowInteropHelper(this).Owner = hwnd;

            ownerWindow = owner;

            locationChangeDebounce = new DispatcherTimer(
                TimeSpan.FromMilliseconds(500),
                DispatcherPriority.Background,
                OnLocationChangeThrottleTick,
                ownerWindow.Dispatcher);
            locationChangeDebounce.Stop();

            ownerLocationChangedHandler = OnOwnerLocationChanged;
            ownerSizeChangedHandler = OnWindowSizeChanged;
            ownerWindow.LocationChanged += ownerLocationChangedHandler;
            ownerWindow.SizeChanged += ownerSizeChangedHandler;
        }

        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            PositionWindow();
        }

        private void OnOwnerLocationChanged(object? sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            locationChangeDebounce?.Start();
            PositionWindow();
        }

        private void OnLocationChangeThrottleTick(object? sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            locationChangeDebounce?.Stop();
            PositionWindow();
        }

        private static Window? GetVisibleVsMainWindow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            try {
                if (Package.GetGlobalService(typeof(EnvDTE.DTE)) is not EnvDTE.DTE dte)
                    return null;
                if (dte.MainWindow is not { Visible: true } mainWindow)
                    return null;

                var hwnd = mainWindow.HWnd;
                if (!NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
                    return null;

                return HwndSource.FromHwnd(hwnd)?.RootVisual is Window { IsVisible: true } owner
                    && VisualTreeHelper.GetChildrenCount(owner) >= 1 ? owner : null;
            } catch (COMException) {
                return null;
            }
        }
        private static async Task WaitForMainWindowVisibleAsync(CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);

            if (HasReadyMainWindow())
                return;

            if (Package.GetGlobalService(typeof(SVsShell)) is not IVsShell vsShell)
                return;

            if (IsShellReady(vsShell))
                return;

            var wait = new TaskCompletionSource<object?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var sink = new MainWindowVisibilityEvents(vsShell, wait);
            uint cookie = 0;

            try {
                ErrorHandler.ThrowOnFailure(vsShell.AdviseShellPropertyChanges(sink, out cookie));
                await Task.WhenAny(wait.Task, Task.Delay(MainWindowWaitTimeout, ct));
                ct.ThrowIfCancellationRequested();
            } finally {
                if (cookie != 0)
                    vsShell.UnadviseShellPropertyChanges(cookie);
            }
        }

        internal static bool IsMainWindowReady()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return Package.GetGlobalService(typeof(SVsShell)) is IVsShell shell
                && IsShellReady(shell);
        }

        private static bool IsShellReady(IVsShell vsShell)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            return !IsShellModal(vsShell) && HasReadyMainWindow();
        }

        private static bool HasReadyMainWindow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetVisibleVsMainWindow() != null;
        }

        private static bool IsShellModal(IVsShell vsShell)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return TryGetShellBoolProperty(vsShell, (int)__VSSPROPID4.VSSPROPID_IsModal);
        }

        private static bool TryGetShellBoolProperty(IVsShell vsShell, int propertyId)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (ErrorHandler.Failed(vsShell.GetProperty(propertyId, out var value)))
                return false;

            return value switch
            {
                bool boolValue => boolValue,
                int intValue => intValue != 0,
                _ => false
            };
        }

        private void PositionWindow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!IsLoaded || closing || ownerWindow is not { IsVisible: true } owner)
                return;

            var ownerHandle = new WindowInteropHelper(owner).Handle;
            var toastHandle = new WindowInteropHelper(this).Handle;
            if (ownerHandle == IntPtr.Zero || toastHandle == IntPtr.Zero)
                return;

            var monitor = NativeMethods.MonitorFromWindow(ownerHandle,
                NativeMethods.MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero)
                return;
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref info))
                return;
            if (!NativeMethods.GetWindowRect(ownerHandle, out var ownerBounds))
                return;

            // Maximized window bounds can include resize borders outside the work area.
            var bounds = info.WorkArea;
            var dpi = VisualTreeHelper.GetDpi(owner);
            var right = Math.Min(ownerBounds.Right, bounds.Right);
            var bottom = Math.Min(ownerBounds.Bottom, bounds.Bottom);
            var x = Math.Max(bounds.Left, right - (int)Math.Ceiling(
                (ActualWidth + RightMargin) * dpi.DpiScaleX));
            var y = Math.Max(bounds.Top, bottom - (int)Math.Ceiling(
                (ActualHeight + BottomMargin) * dpi.DpiScaleY));

            NativeMethods.SetWindowPos(toastHandle, IntPtr.Zero, x, y, 0, 0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        }


        private void BeginCloseAnimation()
        {
            if (closing)
                return;

            closing = true;
            dismissTimer.Stop();

            var transform = new TranslateTransform();
            RenderTransform = transform;

            var fade = new DoubleAnimation(1, 0, AnimationDuration);
            Storyboard.SetTarget(fade, this);
            Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));

            var slide = new DoubleAnimation(0, -30, AnimationDuration);
            Storyboard.SetTarget(slide, transform);
            Storyboard.SetTargetProperty(slide, new PropertyPath(TranslateTransform.XProperty));

            var sb = new Storyboard();
            sb.Children.Add(fade);
            sb.Children.Add(slide);
            sb.Completed += (_, _) => Close();
            sb.Begin();
        }

        private async Task NotifyClosedAsync(ToastCloseReason reason)
        {
            try {
                await onClosed!(reason, CancellationToken.None);
            } catch (Exception ex) {
                extensionLog.Warning($"Toast close handler failed: {ex.Message}");
            }
        }

        private void BuildActionButtons(NotificationAction? primary, NotificationAction? secondary)
        {
            if (primary == null && secondary == null) {
                ActionsPanel.Visibility = Visibility.Collapsed;
                return;
            }

            var style = (Style)FindResource("ToastActionButtonStyle");
            foreach (var action in new[] { primary, secondary }) {
                if (action is null)
                    continue;
                var button = new Button { Content = action.Text, Style = style, Tag = action };
                button.Click += OnActionButtonClick;
                ActionsPanel.Children.Add(button);
            }
        }

        private void OnActionButtonClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: NotificationAction action })
                return;
            closeReason = ToastCloseReason.ActionInvoked;
            BeginCloseAnimation();
            _ = ExecuteActionAsync(action);
        }

        private async Task ExecuteActionAsync(NotificationAction action)
        {
            try {
                await action.ExecuteAsync(CancellationToken.None);
            } catch (Exception ex) {
                extensionLog.Warning($"Toast action '{action.Text}' failed: {ex.Message}");
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
            => BeginCloseAnimation();

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect MonitorArea;
            public NativeRect WorkArea;
            public uint Flags;
        }

        private static class NativeMethods
        {
            public const uint MonitorDefaultToNearest = 2;
            public const uint SwpNoSize = 0x0001;
            public const uint SwpNoZOrder = 0x0004;
            public const uint SwpNoActivate = 0x0010;

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsWindow(IntPtr hWnd);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool IsWindowVisible(IntPtr hWnd);

            [DllImport("user32.dll")]
            public static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

            [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool GetWindowRect(IntPtr hWnd, out NativeRect bounds);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y,
                int width, int height, uint flags);
        }


        private sealed class MainWindowVisibilityEvents : IVsShellPropertyEvents
        {
            private readonly IVsShell vsShell;
            private readonly TaskCompletionSource<object?> wait;

            public MainWindowVisibilityEvents(IVsShell vsShell, TaskCompletionSource<object?> wait)
            {
                this.vsShell = vsShell;
                this.wait = wait;
            }

            public int OnShellPropertyChange(int propid, object var)
            {
                ThreadHelper.ThrowIfNotOnUIThread();

                var isModalOrMainWindowProperty  = propid
                    is (int)__VSSPROPID4.VSSPROPID_IsModal
                    or (int)__VSSPROPID2.VSSPROPID_MainWindowVisibility;

                if (isModalOrMainWindowProperty  && IsShellReady(vsShell))
                    wait.TrySetResult(null);

                return VSConstants.S_OK;
            }
        }
    }
}
