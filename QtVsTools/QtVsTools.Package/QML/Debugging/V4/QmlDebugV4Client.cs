// Copyright (C) 2025 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only WITH Qt-GPL-exception-1.0

using System.Threading;

namespace QtVsTools.Qml.Debug.V4
{
    enum DebugClientState { Unavailable, Disconnected, Connecting, Connected, Disconnecting }

    interface IConnectionEventSink
    {
        bool QueryRuntimeFrozen();

        void NotifyStateTransition(
            DebugClient client,
            DebugClientState oldState,
            DebugClientState newState);

        void NotifyMessageReceived(
            DebugClient client,
            string messageType,
            byte[] messageParams);
    }

    /// <summary>
    /// Connection to the QML debug server of a running application, carrying V4 messages.
    /// </summary>
    /// <remarks>
    /// TODO: Carry the messages over the managed QML debug transport of Qt QML Tools
    /// (Qt.VisualStudio.Qml.Debug). Until then no transport exists: <see cref="Create"/>
    /// returns null, which the protocol reports as an unavailable debugger.
    /// </remarks>
    class DebugClient : Finalizable
    {
        // TODO: Remove, together with its use in the launcher, once Qt QML Tools provides the
        //       QML debug transport.
        public static bool IsAvailable => false;

        public uint? ThreadId => null;

        public DebugClientState State => DebugClientState.Unavailable;

        public static DebugClient Create(IConnectionEventSink sink) => null;

        private DebugClient()
        { }

        public EventWaitHandle Connect(string hostName, ushort hostPort) => null;

        public EventWaitHandle StartLocalServer(string fileName) => null;

        public bool Disconnect() => false;

        public bool SendMessage(string messageType, byte[] messageParams) => false;
    }
}
