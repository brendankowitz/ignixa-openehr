// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Xml;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <content>The NewContribution envelope in canonical XML.</content>
internal sealed partial class ContributionRequest
{
    private const string NotCanonicalXmlMessage = $"The request body is not canonical XML for a {RmTypeName}.";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";
    private const string XsNamespace = "http://www.w3.org/2001/XMLSchema";

    // The structural budgets of OpenEhrXml's reader, which reads every RM value of the envelope: 256 levels below and
    // including a value's root element, and 64 XML attributes (namespace declarations included) on any element. The
    // deepest values, a commit audit's committer, start at XmlReader depth 3 (contribution, versions, commit_audit), so the
    // envelope reads no element at depth 3 + 256 or deeper.
    private const int RmXmlMaxDepth = 256;
    private const int MaxXmlDepth = 3 + RmXmlMaxDepth;
    private const int MaxXmlAttributesPerElement = 64;

    private static readonly char[] XmlWhitespace = [' ', '\t', '\r', '\n'];

    private enum XmlScan
    {
        Readable,
        TooManyVersions,
        NotCanonical,
    }

    /// <summary>
    /// Reads <paramref name="body"/>, a NewContribution in canonical XML, refusing more than <paramref name="maxVersions"/>
    /// versions, into what <see cref="Parse"/> reads from its JSON form.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The envelope is the JSON form's object tree as XML elements, as canonical XML writes RM objects: a root element
    /// <c>contribution</c> in either openEHR namespace, every element in that namespace, each attribute an element of its
    /// name (a <c>versions</c> element per version) and a <c>_type</c> an <c>xsi:type</c>, unprefixed or with a prefix bound to
    /// that namespace. The root may also carry <c>xsi:schemaLocation</c> and <c>xsi:noNamespaceSchemaLocation</c> (ignored,
    /// never resolved). An audit's <c>system_id</c> is text only. Every other attribute holds an RM value, which
    /// <see cref="OpenEhrXml"/> reads at its slot's static type, re-rooted as a document of its own in the envelope's
    /// namespace: its <c>xsi:type</c> prefixes are resolved where the body declares them, and an XML attribute in another
    /// namespace is not canonical. The checks and messages are the JSON form's; a version list with no <c>versions</c> element
    /// is empty, as XML has no other form for it, and an <c>attestations</c> element is a non-empty list.
    /// </para>
    /// <para>
    /// The body, already within the JSON body limit, is read twice by a parser that refuses DTDs and resolves nothing.
    /// The first pass checks that it is well-formed XML within the RM reader's budgets (<see cref="OpenEhrXmlReaderOptions.Default"/>
    /// totals, and per element its depth and attribute count, mirrored here) and counts the root's <c>versions</c>, stopping
    /// at the first past the bound, which is then the answer (<c>versions has more than N items.</c>) whatever follows; the
    /// second reads the envelope and the RM values in it. Any XML that is not a canonical envelope, any RM value that
    /// <see cref="OpenEhrXml"/> refuses and an RM value longer, once re-rooted, than the RM reader's default document budget
    /// or the body are one fixed message that neither quotes nor locates the input. Otherwise the first problem in document
    /// order is the answer.
    /// </para>
    /// </remarks>
    public static OpenEhrResult<ContributionRequest> ParseXml(byte[] body, int maxVersions)
    {
        switch (ScanXml(body, maxVersions))
        {
            case XmlScan.TooManyVersions:
                return TooManyVersions(maxVersions);
            case XmlScan.NotCanonical:
                return NotCanonicalXml();
        }

        try
        {
            using XmlReader reader = CreateXmlReader(body);
            long maxValueLength = Math.Max(OpenEhrXmlReaderOptions.Default.MaxDocumentSize, body.Length);

            return new XmlEnvelopeReader(reader, maxValueLength).Contribution();
        }
        catch (XmlEnvelopeException exception)
        {
            return exception.Problem;
        }
        catch (XmlException)
        {
            // Not expected, as the scan has read the same bytes with the same parser; the parser's message quotes the
            // input, so the answer is the fixed one.
            return NotCanonicalXml();
        }
    }

    private static OpenEhrProblem.Invalid NotCanonicalXml() => Invalid(NotCanonicalXmlMessage);

    private static XmlScan ScanXml(byte[] body, int maxVersions)
    {
        OpenEhrXmlReaderOptions budgets = OpenEhrXmlReaderOptions.Default;
        int elements = 0;
        long attributes = 0;
        int textNodes = 0;
        int versions = 0;
        string? ns = null;
        try
        {
            using XmlReader reader = CreateXmlReader(body);
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        int count = reader.AttributeCount;
                        attributes += count;
                        if (reader.Depth >= MaxXmlDepth || ++elements > budgets.MaxElements
                            || count > MaxXmlAttributesPerElement || attributes > budgets.MaxAttributes)
                        {
                            return XmlScan.NotCanonical;
                        }

                        if (reader.Depth == 0)
                        {
                            if (reader.LocalName != "contribution" || reader.NamespaceURI is not (OpenEhrXml.V1NamespaceUri or OpenEhrXml.V2NamespaceUri))
                            {
                                return XmlScan.NotCanonical;
                            }

                            ns = reader.NamespaceURI;
                        }
                        else if (reader.Depth == 1 && reader.LocalName == "versions" && reader.NamespaceURI == ns && ++versions > maxVersions)
                        {
                            return XmlScan.TooManyVersions;
                        }

                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                        if (++textNodes > budgets.MaxTextNodes)
                        {
                            return XmlScan.NotCanonical;
                        }

                        break;
                }
            }
        }
        catch (XmlException)
        {
            // Malformed, a DTD, characters or an encoding the parser refuses, or more characters than the body has bytes.
            return XmlScan.NotCanonical;
        }

        return XmlScan.Readable;
    }

    // The parser OpenEhrXml reads untrusted input with: no DTD (so no entity is declared or expanded), nothing resolved,
    // comments and processing instructions skipped, whitespace kept, characters checked, and no more characters than the
    // body has bytes. Each reader has its own name table, so the untrusted names are collected with it.
    private static XmlReader CreateXmlReader(byte[] body) => XmlReader.Create(
        new MemoryStream(body, writable: false),
        new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = false,
            CheckCharacters = true,
            CloseInput = true,
            MaxCharactersInDocument = Math.Max(1, body.Length),
        });

    // As OpenEhrXml writes: a carriage return stays a character reference, so the value reads back as it was read.
    private static XmlWriterSettings CreateValueWriterSettings() => new()
    {
        OmitXmlDeclaration = true,
        Indent = false,
        NewLineHandling = NewLineHandling.Entitize,
        CheckCharacters = true,
    };

    // The envelope reader streams, so the first problem ends the read from wherever it is met.
    [SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "Internal unwinding signal; always caught inside ParseXml and converted to its problem.")]
    [SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Every instance carries the problem it signals.")]
    private sealed class XmlEnvelopeException(OpenEhrProblem.Invalid problem) : Exception
    {
        public OpenEhrProblem.Invalid Problem { get; } = problem;
    }

    // Reads a body the scan accepted. Each method starts with the reader on its element's start tag and leaves it on the
    // node after the element's end.
    private sealed class XmlEnvelopeReader(XmlReader reader, long maxValueLength)
    {
        private string _ns = string.Empty;

        public ContributionRequest Contribution()
        {
            reader.MoveToContent();
            _ns = reader.NamespaceURI;
            EnvelopeType(ContributionTypes, isRoot: true);

            Guid? uid = null;
            List<ContributionVersionInput> versions = [];
            AuditInput? audit = null;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (string name in ChildElements())
            {
                if (name == "versions")
                {
                    versions.Add(Version(versions.Count));
                    continue;
                }

                Once(seen, name);
                switch (name)
                {
                    case "uid":
                        uid = EhrRouteParameters.TryParseUuid(Rm<HierObjectId>().Value, out Guid parsed) ? parsed : throw Refuse(NotAContributionUid());
                        break;
                    case "audit":
                        audit = Audit("audit");
                        break;
                    default:
                        throw Refuse();
                }
            }

            return new ContributionRequest(uid, versions, audit ?? throw Refuse(AuditRequired()));
        }

        private static XmlEnvelopeException Refuse() => new(NotCanonicalXml());

        private static XmlEnvelopeException Refuse(OpenEhrProblem.Invalid problem) => new(problem);

        private static void Once(HashSet<string> seen, string name)
        {
            if (!seen.Add(name))
            {
                throw Refuse();
            }
        }

        private ContributionVersionInput Version(int index)
        {
            string field = string.Create(CultureInfo.InvariantCulture, $"versions[{index}]");

            // uid and contribution are ORIGINAL_VERSION attributes the server assigns: read for their form only, then dropped.
            bool original = EnvelopeType(VersionTypes, isRoot: false) == "ORIGINAL_VERSION";
            ObjectVersionId? precedingVersionUid = null;
            DvCodedText? lifecycleState = null;
            Locatable? data = null;
            AuditInput audit = AuditInput.Empty;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (string name in ChildElements())
            {
                Once(seen, name);
                switch (name)
                {
                    case "preceding_version_uid":
                        precedingVersionUid = Rm<ObjectVersionId>();
                        break;
                    case "lifecycle_state":
                        lifecycleState = Rm<DvCodedText>();
                        break;
                    case "data":
                        data = Rm<Locatable>();
                        break;
                    case "commit_audit":
                        audit = Audit($"{field}.commit_audit");
                        break;
                    case "signature" or "attestations":
                        throw Refuse(NotSupported(field, name));
                    case "uid" when original:
                        ServerAssigned(Rm<ObjectVersionId>(), field, name, "OBJECT_VERSION_ID");
                        break;
                    case "contribution" when original:
                        ServerAssigned(Rm<ObjectRef>(), field, name, "OBJECT_REF");
                        break;
                    default:
                        throw Refuse();
                }
            }

            return new ContributionVersionInput(data, precedingVersionUid, audit with { LifecycleState = lifecycleState });
        }

        private static void ServerAssigned(object value, string field, string name, string rmType)
        {
            if (!IsWellFormed(value))
            {
                throw Refuse(NotWellFormed(field, name, rmType));
            }
        }

        private AuditInput Audit(string field)
        {
            EnvelopeType(AuditTypes, isRoot: false);
            DvCodedText? changeType = null;
            DvText? description = null;
            PartyProxy? committer = null;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (string name in ChildElements())
            {
                Once(seen, name);
                switch (name)
                {
                    case "system_id":
                        if (!IsSystemId(Text()))
                        {
                            throw Refuse(NotASystemId(field));
                        }

                        break;
                    case "time_committed":
                        // Read for its form only: the server stamps the commit time.
                        if (!Rm<DvDateTime>().TryParseValue(out _))
                        {
                            throw Refuse(NotADateTime(field));
                        }

                        break;
                    case "change_type":
                        changeType = Rm<DvCodedText>();
                        break;
                    case "description":
                        description = Rm<DvText>();
                        break;
                    case "committer":
                        committer = Rm<PartyProxy>();
                        break;
                    default:
                        throw Refuse();
                }
            }

            return new AuditInput(committer, description, changeType);
        }

        // An envelope element's XML attributes: namespace declarations, an xsi:type naming one of types (returned; null when
        // absent) and, on the root, the schema locations.
        private string? EnvelopeType(string[] types, bool isRoot)
        {
            string? type = null;
            for (bool more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            {
                switch (reader.NamespaceURI)
                {
                    case XmlnsNamespace:
                        break;
                    case XsiNamespace when reader.LocalName == "type":
                        type = TypeName(reader.Value) is { } name && types.Contains(name, StringComparer.Ordinal) ? name : throw Refuse();
                        break;
                    case XsiNamespace when isRoot && reader.LocalName is "schemaLocation" or "noNamespaceSchemaLocation":
                        break;
                    default:
                        throw Refuse();
                }
            }

            reader.MoveToElement();

            return type;
        }

        // The children of the element the reader is on, by local name: each is yielded with the reader on its start tag, for
        // the caller to read to its end (or refuse). Whitespace between them is skipped; anything else not in the envelope's
        // namespace is not canonical.
        private IEnumerable<string> ChildElements()
        {
            bool empty = reader.IsEmptyElement;
            reader.Read();
            if (empty)
            {
                yield break;
            }

            while (reader.NodeType != XmlNodeType.EndElement)
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element when reader.NamespaceURI == _ns:
                        yield return reader.LocalName;
                        break;
                    case XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                        reader.Read();
                        break;
                    default:
                        throw Refuse();
                }
            }

            reader.Read();
        }

        // The string an element holds, with no child element and no XML attribute but namespace declarations.
        private string Text()
        {
            for (bool more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            {
                if (reader.NamespaceURI != XmlnsNamespace)
                {
                    throw Refuse();
                }
            }

            reader.MoveToElement();
            bool empty = reader.IsEmptyElement;
            reader.Read();
            if (empty)
            {
                return string.Empty;
            }

            StringBuilder text = new();
            while (reader.NodeType != XmlNodeType.EndElement)
            {
                if (reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
                {
                    throw Refuse();
                }

                text.Append(reader.Value);
                reader.Read();
            }

            reader.Read();

            return text.ToString();
        }

        // Only OpenEhrXmlException is a value that is not canonical XML for a T; anything else is a defect and propagates.
        private T Rm<T>()
            where T : class
        {
            string xml = Value();
            try
            {
                return OpenEhrXml.Deserialize<T>(xml, new OpenEhrXmlReaderOptions { MaxDocumentSize = maxValueLength });
            }
            catch (OpenEhrXmlException)
            {
                throw Refuse();
            }
        }

        // The element the reader is on as a document of its own, as OpenEhrXml writes one: every element in the envelope's
        // namespace as the default namespace, xsi and xs declared on the root, each xsi:type as the name it resolves to
        // where the body declares its prefix (unprefixed for the envelope's namespace, xs: for XML Schema), and XML
        // attributes in no namespace as they are. Escaping grows text up to sixfold, so text and attribute values are
        // written in chunks and the length is checked after each: no more than a chunk's worth is written past the budget.
        private string Value()
        {
            using StringWriter text = new(CultureInfo.InvariantCulture);
            using (XmlWriter writer = XmlWriter.Create(text, CreateValueWriterSettings()))
            {
                int depth = reader.Depth;
                bool empty = StartElement(writer, text, isRoot: true);
                reader.Read();
                if (!empty)
                {
                    while (reader.Depth > depth)
                    {
                        switch (reader.NodeType)
                        {
                            case XmlNodeType.Element:
                                StartElement(writer, text, isRoot: false);
                                break;
                            case XmlNodeType.EndElement:
                                writer.WriteFullEndElement();
                                break;
                            case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                                WriteChunked(writer, text, reader.Value);
                                break;
                            default:
                                throw Refuse();
                        }

                        reader.Read();
                        WithinBudget(writer, text);
                    }

                    writer.WriteFullEndElement();
                    reader.Read();
                }
            }

            return text.ToString();
        }

        // Writes the start tag of the element the reader is on (and its end, when it is empty, returning true).
        private bool StartElement(XmlWriter writer, StringWriter text, bool isRoot)
        {
            if (reader.NamespaceURI != _ns)
            {
                throw Refuse();
            }

            bool empty = reader.IsEmptyElement;
            writer.WriteStartElement(reader.LocalName, _ns);
            if (isRoot)
            {
                writer.WriteAttributeString("xmlns", "xsi", null, XsiNamespace);
                writer.WriteAttributeString("xmlns", "xs", null, XsNamespace);
            }

            for (bool more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
            {
                switch (reader.NamespaceURI)
                {
                    case XmlnsNamespace:
                        break;
                    case "":
                        writer.WriteStartAttribute(reader.LocalName);
                        WriteChunked(writer, text, reader.Value);
                        writer.WriteEndAttribute();
                        break;
                    case XsiNamespace when reader.LocalName == "type":
                        writer.WriteStartAttribute("xsi", "type", XsiNamespace);
                        WriteChunked(writer, text, TypeName(reader.Value) ?? throw Refuse());
                        writer.WriteEndAttribute();
                        break;
                    default:
                        throw Refuse();
                }
            }

            reader.MoveToElement();
            if (empty)
            {
                writer.WriteEndElement();
            }

            return empty;
        }

        // Writes value escaped, a chunk at a time, refusing it once the document is over its budget. A chunk never ends
        // between the halves of a surrogate pair, which the writer would refuse.
        private void WriteChunked(XmlWriter writer, StringWriter text, string value)
        {
            const int ChunkLength = 4096;
            for (int start = 0; start < value.Length;)
            {
                int length = Math.Min(ChunkLength, value.Length - start);
                if (start + length < value.Length && char.IsHighSurrogate(value[start + length - 1]))
                {
                    length--;
                }

                writer.WriteString(value.Substring(start, length));
                WithinBudget(writer, text);
                start += length;
            }
        }

        private void WithinBudget(XmlWriter writer, StringWriter text)
        {
            writer.Flush();
            if (text.GetStringBuilder().Length > maxValueLength)
            {
                throw Refuse();
            }
        }

        // The xsi:type the reader is on as a name with no prefix of the body's: unprefixed when it names a type in the
        // envelope's namespace, xs: when in XML Schema's; null for a prefix bound to neither or not bound at all.
        private string? TypeName(string value)
        {
            string text = value.Trim(XmlWhitespace);
            int colon = text.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                return text;
            }

            if (colon == 0)
            {
                return null;
            }

            string localName = text[(colon + 1)..];
            string? ns = reader.LookupNamespace(text[..colon]);

            return ns == _ns ? localName : ns == XsNamespace ? "xs:" + localName : null;
        }
    }
}
