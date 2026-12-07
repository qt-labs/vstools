// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Settings.QmlLanguageServer
{
    /// <summary>
    /// Reads the QML Language Server settings that QtBridge.registration.json declares, from
    /// the Visual Studio settings (2026 and later).
    /// </summary>
    internal sealed class UnifiedQmlLanguageServerSettingsProvider
        : IQmlLanguageServerSettingsProvider, IDisposable
    {
        private const string Category = "qt.bridge.qmlLanguageServer.";

        private readonly AsyncLazy<ISettingsReader?> reader;
        private IDisposable? subscription;

        public UnifiedQmlLanguageServerSettingsProvider()
        {
            reader = new AsyncLazy<ISettingsReader?>(CreateReaderAsync,
                ThreadHelper.JoinableTaskFactory);
        }

        public event Action? Changed;

        public async Task<QmlLanguageServerOptions> GetOptionsAsync(CancellationToken ct)
        {
            try {
                if (await reader.GetValueAsync(ct) is not { } settings)
                    return QmlLanguageServerOptions.Default;

                return new QmlLanguageServerOptions(
                    SemanticTokenDeltasEnabled: Get(settings, "semanticTokenDeltasEnabled", false),
                    Logging: LoggingOptions.Create(
                        Get(settings, "qmllsLogEnabled", false),
                        Get(settings, "qmllsLogDirectory", ""),
                        Get(settings, "lspLogEnabled", false),
                        Get(settings, "lspLogDirectory", "")));
            } catch (Exception ex) when (ex is not OperationCanceledException) {
                return QmlLanguageServerOptions.Default;
            }
        }

        public void Dispose() => subscription?.Dispose();

        private async Task<ISettingsReader?> CreateReaderAsync()
        {
            var manager = await AsyncServiceProvider.GlobalProvider
                .GetServiceAsync(typeof(SVsUnifiedSettingsManager)) as ISettingsManager;
            var settings = manager?.GetReader();
            subscription = settings?.SubscribeToChanges(_ => Changed?.Invoke(), Category + "*");
            return settings;
        }

        private static T Get<T>(ISettingsReader settings, string name, T defaultValue)
            where T : notnull
        {
            var result = settings.GetValue<T>(Category + name);
            return result.Outcome == SettingRetrievalOutcome.Success && result.Value is { } value
                ? value
                : defaultValue;
        }
    }

    /// <summary>
    /// The service of the Visual Studio settings; its type is not public, VS finds the service
    /// by this GUID.
    /// </summary>
    [Guid("e3684f31-344e-42ea-9047-b620fdc7ac25")]
    internal interface SVsUnifiedSettingsManager;
}
