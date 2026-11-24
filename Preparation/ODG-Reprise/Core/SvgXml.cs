// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Threading;
using System.Xml;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>One non-resolving XML policy for file import and direct SVG parsing.</summary>
internal static class SvgXml
{
    internal static XmlReaderSettings CreateSettings() => new()
    {
        // Real SVG 1.1 sources declare an external DTD but use no DTD entities.
        // Ignore the declaration; custom entity references remain undeclared errors.
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        MaxCharactersFromEntities = 64 * 1024,
        MaxCharactersInDocument = Persistence.ProjectPersistenceLimits.MaxFileSizeBytes
    };

    internal static XmlDocument Load(string content, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
        using var input = new StringReader(content);
        using var reader = new CancellableReader(XmlReader.Create(input, CreateSettings()), token);
        document.Load(reader);
        token.ThrowIfCancellationRequested();
        return document;
    }

    private sealed class CancellableReader(XmlReader reader, CancellationToken token) : XmlReader
    {
        public override bool Read() { token.ThrowIfCancellationRequested(); return reader.Read(); }
        public override int AttributeCount => reader.AttributeCount;
        public override string BaseURI => reader.BaseURI;
        public override int Depth => reader.Depth;
        public override bool EOF => reader.EOF;
        public override bool HasValue => reader.HasValue;
        public override bool IsEmptyElement => reader.IsEmptyElement;
        public override string LocalName => reader.LocalName;
        public override string NamespaceURI => reader.NamespaceURI;
        public override XmlNameTable NameTable => reader.NameTable;
        public override XmlNodeType NodeType => reader.NodeType;
        public override string Prefix => reader.Prefix;
        public override ReadState ReadState => reader.ReadState;
        public override string Value => reader.Value;
        public override string Name => reader.Name;
        public override XmlReaderSettings? Settings => reader.Settings;
        public override bool CanResolveEntity => reader.CanResolveEntity;
        public override XmlSpace XmlSpace => reader.XmlSpace;
        public override string XmlLang => reader.XmlLang;
        public override string? GetAttribute(string name) => reader.GetAttribute(name);
        public override string? GetAttribute(string name, string? namespaceURI) => reader.GetAttribute(name, namespaceURI);
        public override string GetAttribute(int i) => reader.GetAttribute(i);
        public override string? LookupNamespace(string prefix) => reader.LookupNamespace(prefix);
        public override bool MoveToAttribute(string name) => reader.MoveToAttribute(name);
        public override bool MoveToAttribute(string name, string? ns) => reader.MoveToAttribute(name, ns);
        public override bool MoveToElement() => reader.MoveToElement();
        public override bool MoveToFirstAttribute() => reader.MoveToFirstAttribute();
        public override bool MoveToNextAttribute() => reader.MoveToNextAttribute();
        public override bool ReadAttributeValue() => reader.ReadAttributeValue();
        public override void ResolveEntity() => reader.ResolveEntity();
        public override void Close() => reader.Close();
    }
}
