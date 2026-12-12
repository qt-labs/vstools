// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;

namespace Qt.VisualStudio.Shared.WhatsNew
{
    internal enum WhatsNewStartup
    {
        /// <summary> This version was already announced. </summary>
        None,
        /// <summary> No version was announced before: open the page. </summary>
        FirstRun,
        /// <summary> An earlier version was announced: show a toast. </summary>
        Updated
    }

    /// <summary>
    /// The parts of What's New that need no Visual Studio: what to do at startup, the page per
    /// theme and the links of the page.
    /// </summary>
    internal static class WhatsNewPage
    {
        public static WhatsNewStartup GetStartup(string? lastSeenVersion, string currentVersion)
        {
            if (string.Equals(lastSeenVersion, currentVersion, StringComparison.OrdinalIgnoreCase))
                return WhatsNewStartup.None;
            return string.IsNullOrWhiteSpace(lastSeenVersion)
                ? WhatsNewStartup.FirstRun
                : WhatsNewStartup.Updated;
        }

        /// <summary>
        /// Sets the theme of the page template, which marks it as data-theme="THEME".
        /// </summary>
        public static string Render(string template, string theme) =>
            template.Replace("data-theme=\"THEME\"", $"data-theme=\"{theme}\"");

        /// <summary>
        /// Returns the web address a link of the page opens in the browser, or null.
        /// </summary>
        public static string? GetExternalLink(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return null;
            return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps
                ? uri.AbsoluteUri
                : null;
        }

        /// <summary> Returns the action of a link of the form scheme://action, or null. </summary>
        public static string? GetAction(string url, string scheme)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return null;
            return string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase)
                ? uri.Host
                : null;
        }
    }
}
