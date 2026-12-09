// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

#nullable enable

using System;

namespace Qt.VisualStudio.Shared.Notifications
{
    /// <summary>
    /// The parameter of the command that invokes an action of a durable tool window
    /// notification: the notification and the action, "{notification GUID}|{action id}".
    /// </summary>
    internal static class NotificationCommandParameter
    {
        public static string Format(Guid notificationId, string actionId)
            => notificationId.ToString("D") + "|" + actionId;

        public static bool TryParse(string? value, out Guid notificationId, out string actionId)
        {
            notificationId = Guid.Empty;
            actionId = "";
            if (value == null || string.IsNullOrWhiteSpace(value))
                return false;

            var separator = value.IndexOf('|');
            if (separator <= 0 || separator == value.Length - 1)
                return false;
            if (!Guid.TryParse(value.Substring(0, separator), out notificationId))
                return false;

            actionId = value.Substring(separator + 1);
            return !string.IsNullOrWhiteSpace(actionId);
        }
    }
}
