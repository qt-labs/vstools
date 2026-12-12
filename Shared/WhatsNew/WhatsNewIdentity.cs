// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;
using System.Collections.Generic;

namespace Qt.VisualStudio.Shared.WhatsNew
{
    /// <summary>
    /// What one extension shows in What's New. The ids are stored by Visual Studio with
    /// durable notifications, so they must stay the same across versions.
    /// </summary>
    internal sealed class WhatsNewIdentity
    {
        public WhatsNewIdentity(
            string productName,
            string currentVersion,
            string pageTemplatePath,
            string dataDirectory,
            string actionIdPrefix,
            Guid reminderNotificationId,
            string pageActionScheme,
            IReadOnlyDictionary<string, Action> pageActions,
            WhatsNewFallback fallback)
        {
            ProductName = productName;
            CurrentVersion = currentVersion;
            PageTemplatePath = pageTemplatePath;
            DataDirectory = dataDirectory;
            ActionIdPrefix = actionIdPrefix;
            ReminderNotificationId = reminderNotificationId;
            PageActionScheme = pageActionScheme;
            PageActions = pageActions;
            Fallback = fallback;
        }

        public string ProductName { get; }
        public string CurrentVersion { get; }

        /// <summary> The page, with data-theme="THEME" for the theme. </summary>
        public string PageTemplatePath { get; }

        /// <summary> Holds the page per theme and the WebView2 profile. </summary>
        public string DataDirectory { get; }

        /// <summary> Prefix of the ids of the durable notification actions. </summary>
        public string ActionIdPrefix { get; }

        /// <summary> Lets a reminder replace the one of an earlier version or session. </summary>
        public Guid ReminderNotificationId { get; }

        /// <summary>
        /// The scheme of the links on the page that run a <see cref="PageActions"/>.
        /// </summary>
        public string PageActionScheme { get; }
        public IReadOnlyDictionary<string, Action> PageActions { get; }

        public WhatsNewFallback Fallback { get; }
    }

    /// <summary> The web page to open where the What's New page cannot be shown. </summary>
    internal sealed class WhatsNewFallback
    {
        public WhatsNewFallback(string url, string actionId, string actionLabel, string name)
        {
            Url = url;
            ActionId = actionId;
            ActionLabel = actionLabel;
            Name = name;
        }

        public string Url { get; }

        /// <summary> The full id of its durable notification action. </summary>
        public string ActionId { get; }
        public string ActionLabel { get; }

        /// <summary> Used in a sentence, as in "See what's new on {Name}." </summary>
        public string Name { get; }
    }

    /// <summary> Which version the user has seen announced and which one in What's New. </summary>
    internal interface IWhatsNewState
    {
        string? LastSeenVersion { get; set; }
        string? LastOpenedVersion { get; set; }
    }
}
