// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Settings.Logging
{
    [Guid("29BCC2DF-08F9-42B7-97B3-AE975BA32592")]
    internal interface IBridgeLogSettingsService : ICachingExternalSettingsProvider;

    /// <summary>
    /// The Logging region of the Visual Studio 2026 settings: the log verbosity, and a button
    /// that opens the log folder.
    /// </summary>
    internal sealed class BridgeLogSettingsService : IBridgeLogSettingsService, IDisposable
    {
        private const string VerbosityMoniker = "logVerbosity";

        private readonly IServiceProvider serviceProvider;
        private readonly object pendingLock = new();
        private string? pending;
        private bool committing;

        public BridgeLogSettingsService(IServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider;
            BridgeLogSettings.Changed += OnChanged;
        }

        public event EventHandler<ExternalSettingsChangedEventArgs>? SettingValuesChanged;

        public event EventHandler<EnumSettingChoicesChangedEventArgs>? EnumSettingChoicesChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<DynamicMessageTextChangedEventArgs>? DynamicMessageTextChanged
        {
            add { }
            remove { }
        }

        public event EventHandler? ErrorConditionResolved
        {
            add { }
            remove { }
        }

        public Task<ExternalSettingOperationResult<T>> GetValueAsync<T>(string moniker,
            CancellationToken cancellationToken) where T : notnull
        {
            if (moniker != VerbosityMoniker)
                return FailureAsync<T>($"Unknown Qt Bridge setting '{moniker}'.");

            string value;
            lock (pendingLock)
                value = pending ?? BridgeLogSettings.Read(serviceProvider);
            return value is T typed
                ? ExternalSettingOperationResult.SuccessResultTask(typed)
                : FailureAsync<T>($"Qt Bridge setting '{moniker}' is not a {typeof(T).Name}.");
        }

        public Task<ExternalSettingOperationResult> SetValueAsync<T>(string moniker, T value,
            CancellationToken cancellationToken) where T : notnull
        {
            if (moniker != VerbosityMoniker || value is not string level
                || !BridgeLogSettings.Levels.Contains(level)) {
                return Task.FromResult<ExternalSettingOperationResult>(
                    new ExternalSettingOperationResult.Failure(
                        $"Invalid value for Qt Bridge setting '{moniker}'.",
                        ExternalSettingsErrorScope.SingleSettingOnly, isTransient: false));
            }
            lock (pendingLock)
                pending = level;
            return ExternalSettingOperationResult.SuccessResultTask();
        }

        public Task<ExternalSettingOperationResult> CommitPendingChangesAsync(
            CancellationToken cancellationToken)
        {
            string? level;
            lock (pendingLock) {
                level = pending;
                pending = null;
            }
            if (level != null) {
                // The page shows what it commits; a refresh now makes it report a conflict.
                committing = true;
                try {
                    BridgeLogSettings.Write(serviceProvider, level);
                } finally {
                    committing = false;
                }
            }
            return ExternalSettingOperationResult.SuccessResultTask();
        }

        public Task<ExternalSettingOperationResult> RefreshCacheAsync(
            CancellationToken cancellationToken)
        {
            lock (pendingLock)
                pending = null;
            SettingValuesChanged?.Invoke(this, ExternalSettingsChangedEventArgs.SomeOrAll);
            return ExternalSettingOperationResult.SuccessResultTask();
        }

        public Task<string> GetMessageTextAsync(string messageId, CancellationToken ct) =>
            Task.FromResult(string.Empty);

        public Task<ExternalSettingOperationResult<IReadOnlyList<EnumChoice>>>
            GetEnumChoicesAsync(string enumSettingMoniker, CancellationToken cancellationToken)
        {
            return ExternalSettingOperationResult.SuccessResultTask<IReadOnlyList<EnumChoice>>([]);
        }

        /// <summary> Opens the log folder: the button of the region. </summary>
        public Task OpenBackingStoreAsync(CancellationToken cancellationToken)
        {
            try {
                var folder = LogFile.DefaultDirectory;
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or System.ComponentModel.Win32Exception) {
                Trace.TraceWarning($"Qt Bridge: cannot open the log folder: {ex.Message}");
            }
            return Task.CompletedTask;
        }

        public void Dispose() => BridgeLogSettings.Changed -= OnChanged;

        private void OnChanged()
        {
            if (!committing)
                SettingValuesChanged?.Invoke(this, ExternalSettingsChangedEventArgs.SomeOrAll);
        }

        private static Task<ExternalSettingOperationResult<T>> FailureAsync<T>(string message)
        {
            return Task.FromResult<ExternalSettingOperationResult<T>>(
                new ExternalSettingOperationResult<T>.Failure(message,
                    ExternalSettingsErrorScope.SingleSettingOnly, isTransient: false));
        }
    }
}
