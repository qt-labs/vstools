// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace QtVsTools.TestAdapter
{
    using Core;
    using Core.Options;

    /// <summary>
    /// The service through which the Visual Studio settings (2026 and later) read and write the
    /// test adapter options of Qt VS Tools.
    /// </summary>
    [Guid(QtTestPageSettingsProvider.ServiceGuidString)]
    public interface IQtTestPageSettingsService : ICachingExternalSettingsProvider
    { }

    /// <summary>
    /// Provides the settings of <see cref="QtTestPage"/>; the Qt version is a choice of the
    /// registered Qt versions.
    /// </summary>
    public sealed class QtTestPageSettingsProvider : RegistrySettingsProvider<QtTestPage>,
        IQtTestPageSettingsService
    {
        public const string ServiceGuidString = "15E52871-5498-4C5E-BF3F-462FF4716E2B";

        public const string QtInstallMoniker = "qtInstall";
        public const string FileNameMoniker = "fileName";
        private const string DefaultQtVersion = "$(DefaultQtVersion)";

        public QtTestPageSettingsProvider()
            : base(() => QtTestPageSettings.Instance)
        { }

        /// <summary> All monikers this provider handles. </summary>
        public static IEnumerable<string> Monikers => Settings.Keys;

        protected override string Validate(string moniker, object value) =>
            moniker == FileNameMoniker ? QtTestPage.ValidateFileName(value as string) : null;

        /// <summary> The reason why a value is invalid, or <c>null</c>; for the tests. </summary>
        public string ValidateValue(string moniker, object value) => Validate(moniker, value);

        public override Task<ExternalSettingOperationResult<IReadOnlyList<EnumChoice>>>
            GetEnumChoicesAsync(string enumSettingMoniker, CancellationToken cancellationToken)
        {
            if (enumSettingMoniker != QtInstallMoniker)
                return base.GetEnumChoicesAsync(enumSettingMoniker, cancellationToken);

            var choices = new List<EnumChoice> { new(DefaultQtVersion, "Default Qt version") };
            choices.AddRange(QtVersionManager.GetVersions()
                .Where(version => VersionInformation.GetOrAddByName(version) != null)
                .Select(version => new EnumChoice(version, version)));
            return ExternalSettingOperationResult
                .SuccessResultTask<IReadOnlyList<EnumChoice>>(choices);
        }
    }
}
