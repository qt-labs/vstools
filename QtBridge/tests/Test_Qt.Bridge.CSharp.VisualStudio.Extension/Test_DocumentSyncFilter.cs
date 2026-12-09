// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR GPL-3.0-only

using System.Text;
using Qt.Bridge.CSharp.VisualStudio.Extension.QmlLanguageServer;

namespace Test_Qt.Bridge.CSharp.VisualStudio.Extension
{
    [TestClass]
    public sealed class Test_DocumentSyncFilter
    {
        private const string Uri = "file:///C:/Project/Main.qml";
        private const string DidOpen = "textDocument/didOpen";
        private const string DidChange = "textDocument/didChange";
        private const string DidClose = "textDocument/didClose";

        private static byte[] Frame(string body) => Encoding.UTF8.GetBytes(
            $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");

        private static byte[] Notification(string method, string paramsJson) => Frame(
            $$"""{"jsonrpc":"2.0","method":"{{method}}","params":""" + paramsJson + "}");

        private static byte[] Open(int version) => Notification(DidOpen,
            $$"""{"textDocument":{"uri":"{{Uri}}","languageId":"qml","version":{{version}},"""
            + """ "text":"x"}}""");

        private static byte[] Change(int version) => Notification(DidChange,
            $$"""{"textDocument":{"version":{{version}},"uri":"{{Uri}}"},"contentChanges":[]}""");

        private static byte[] Close() => Notification(DidClose,
            $$"""{"textDocument":{"uri":"{{Uri}}"}""" + "}");

        private static bool HoldsBack(DocumentSyncFilter filter, string method, byte[] message)
            => filter.TryHoldBack(method, message, out _);

        [TestMethod]
        public void Forwards_Open_Change_And_Close_Of_One_Buffer()
        {
            var filter = new DocumentSyncFilter();

            Assert.IsFalse(HoldsBack(filter, DidOpen, Open(2)));
            Assert.IsFalse(HoldsBack(filter, DidChange, Change(3)));
            Assert.IsFalse(HoldsBack(filter, DidClose, Close()));
            Assert.IsFalse(HoldsBack(filter, DidOpen, Open(2)));
        }

        [TestMethod]
        public void Keeps_The_Document_Open_When_A_Stale_Open_And_Close_Follow_The_New_Open()
        {
            // The order Visual Studio sent after a content type change of an open buffer.
            var filter = new DocumentSyncFilter();

            Assert.IsFalse(HoldsBack(filter, DidOpen, Open(4)));
            Assert.IsTrue(HoldsBack(filter, DidOpen, Open(2)));
            Assert.IsTrue(HoldsBack(filter, DidClose, Close()));
            Assert.IsFalse(HoldsBack(filter, DidChange, Change(5)));
            Assert.IsFalse(HoldsBack(filter, DidClose, Close()));
        }

        [TestMethod]
        public void Forwards_A_Newer_Second_Open_And_Holds_Back_The_First_Close()
        {
            var filter = new DocumentSyncFilter();

            Assert.IsFalse(HoldsBack(filter, DidOpen, Open(2)));
            Assert.IsFalse(HoldsBack(filter, DidOpen, Open(4)));
            Assert.IsTrue(HoldsBack(filter, DidClose, Close()));
            Assert.IsFalse(HoldsBack(filter, DidClose, Close()));
        }

        [TestMethod]
        public void Holds_Back_An_Open_Older_Than_A_Change()
        {
            var filter = new DocumentSyncFilter();

            Assert.IsFalse(HoldsBack(filter, DidOpen, Open(2)));
            Assert.IsFalse(HoldsBack(filter, DidChange, Change(5)));
            Assert.IsTrue(HoldsBack(filter, DidOpen, Open(4)));
        }

        [TestMethod]
        public void Forwards_A_Close_Of_An_Unknown_Document()
        {
            var filter = new DocumentSyncFilter();

            Assert.IsFalse(filter.TryHoldBack(DidClose, Close(), out var uri));
            Assert.AreEqual(Uri, uri);
        }

        [TestMethod]
        public void Forwards_Other_Messages()
        {
            var filter = new DocumentSyncFilter();
            var request = Frame("""{"jsonrpc":"2.0","id":3,"method":"textDocument/hover"}""");

            Assert.IsFalse(filter.TryHoldBack("textDocument/hover", request, out var uri));
            Assert.IsNull(uri);
            Assert.IsFalse(filter.TryHoldBack(null, Frame("""{"id":3,"result":null}"""), out _));
        }
    }
}
