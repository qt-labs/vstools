// Copyright (C) 2026 The Qt Company Ltd.
// SPDX-License-Identifier: LicenseRef-Qt-Commercial OR LGPL-3.0-only

using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using Qt.Bridge.CSharp.VisualStudio.Extension.QmlLanguageServer.Contracts;

namespace Qt.Bridge.CSharp.VisualStudio.Extension.QmlLanguageServer
{
    /// <summary>
    /// Holds back document notifications from VS that would leave qmlls with a closed or
    /// outdated document while the editor still shows it.
    /// </summary>
    /// <remarks>
    /// A content type change by <see cref="QmlDocumentReconnector"/> gives the buffer a new
    /// connection to the language client, which opens the document again. The old connection
    /// can send its own <c>didOpen</c>, with an older version, and its <c>didClose</c> after
    /// that. qmlls then treats the document as closed and rejects every request for it, so the
    /// semantic highlighting disappears. The filter counts the opens per document, forwards a
    /// <c>didClose</c> only for the last one and drops a <c>didOpen</c> that is not newer than
    /// the version qmlls has.
    /// </remarks>
    internal sealed class DocumentSyncFilter
    {
        private sealed class OpenDocument
        {
            public int Opens;
            public int Version;
        }

        private readonly Dictionary<string, OpenDocument> documents = new(StringComparer.Ordinal);

        /// <summary>
        /// Returns <see langword="true"/> if <paramref name="message"/> must not reach qmlls.
        /// <paramref name="uri"/> is the document of a document notification.
        /// </summary>
        public bool TryHoldBack(string? method, byte[] message, out string? uri)
        {
            uri = null;
            if (method is not ("textDocument/didOpen" or "textDocument/didChange"
                or "textDocument/didClose")) {
                return false;
            }
            if (TryReadDocument(message) is not { Uri: { } documentUri } document)
                return false;
            uri = documentUri;

            documents.TryGetValue(documentUri, out var open);
            switch (method) {
            case "textDocument/didOpen":
                var version = document.Version ?? 0;
                if (open == null) {
                    documents[documentUri] = new OpenDocument { Opens = 1, Version = version };
                    return false;
                }
                ++open.Opens;
                if (version <= open.Version)
                    return true;
                open.Version = version;
                return false;
            case "textDocument/didChange":
                if (open != null && document.Version is { } changed)
                    open.Version = changed;
                return false;
            default:
                if (open == null)
                    return false;
                if (--open.Opens > 0)
                    return true;
                documents.Remove(documentUri);
                return false;
            }
        }

        private static TextDocumentDto? TryReadDocument(byte[] message)
        {
            var body = LspByteBuffer.TryExtractBody(message);
            if (body == null)
                return null;
            try {
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(body));
                var serializer = new DataContractJsonSerializer(
                    typeof(TextDocumentNotificationDto));
                return (serializer.ReadObject(ms) as TextDocumentNotificationDto)?.Params
                    ?.TextDocument;
            } catch (Exception) {
                return null;
            }
        }
    }
}
