// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using Microsoft.VisualStudio.Shell;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.Commands
{
    [VisualStudioContribution]
    internal sealed class WhatsNew : Command
    {
        public override CommandConfiguration CommandConfiguration =>
            new("%QtBridge.WhatsNew.DisplayName%")
            {
                Icon = new CommandIconConfiguration(ImageMoniker.KnownValues.Megaphone,
                    IconSettings.IconAndText)
            };

        public override async Task ExecuteCommandAsync(IClientContext ctx, CancellationToken ct)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
            if (ExtensionPackage.Instance is { } package)
                await package.GetWhatsNew().OpenAsync(ct);
        }
    }
}
