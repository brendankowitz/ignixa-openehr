// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Api.ContentNegotiation;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The EHR resource answer, in the representation the request prefers (<see cref="OpenEhrRmContent"/>): the spec's resource
/// (<see cref="OpenEhrRmResources.Ehr"/>) or, with <see cref="OpenEhrCompatibilityOptions.EmbedEhrStatusInEhr"/>, the same
/// resource with the current EHR_STATUS in place of its <c>ehr_status</c> OBJECT_REF. The generated RM <see cref="Ehr"/> types
/// <c>ehr_status</c> as an OBJECT_REF, so the embedded form is composed: as JSON, or as XML whose <c>ehr_status</c> element
/// carries <c>xsi:type="EHR_STATUS"</c>, which the XSD's OBJECT_REF does not admit. Neither form has <c>ehr_access</c>.
/// </summary>
internal static class EhrRepresentation
{
    private const string EhrStatusProperty = "ehr_status";

    // OpenEhrJson's own escaping, so the composed body writes every string as the spec resource does.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // OpenEhrXml's own output settings, so the composed document is written as the spec resource is.
    private static readonly XmlWriterSettings XmlSettings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = false,
        NewLineHandling = NewLineHandling.Entitize,
    };

    /// <summary>A response with <paramref name="statusCode"/> whose body is the EHR resource of <paramref name="ehr"/>.</summary>
    /// <exception cref="InvalidOperationException">
    /// The status is to be embedded and the latest EHR_STATUS version holds no EHR_STATUS: the store is inconsistent.
    /// </exception>
    public static IResult Result(HttpContext context, EhrView ehr, OpenEhrCompatibilityOptions compatibility, int statusCode = StatusCodes.Status200OK)
    {
        Ehr resource = OpenEhrRmResources.Ehr(ehr);
        if (!compatibility.EmbedEhrStatusInEhr)
        {
            return OpenEhrRmContent.Result(context, resource, statusCode);
        }

        return OpenEhrRmContent.Representation(context.Request) switch
        {
            OpenEhrMediaTypes.Json => new OpenEhrBytesResult(WithEmbeddedStatus(resource, CurrentStatus(ehr)), OpenEhrJsonContent.ContentType, statusCode),
            OpenEhrMediaTypes.Xml => OpenEhrRmContent.XmlResult(
                WithEmbeddedStatus(resource, CurrentStatus(ehr), OpenEhrRmContent.XmlNamespace(context)),
                statusCode),
            _ => OpenEhrRmContent.NotAcceptable(),
        };
    }

    // The spec document with the ehr_status element's content replaced by the status's root element: its XML attributes
    // (xsi:type and archetype_node_id; the namespace declarations are the EHR root's too) and its children. Whitespace is
    // preserved because RM strings are written as held.
    private static byte[] WithEmbeddedStatus(Ehr resource, EhrStatus status, OpenEhrXmlNamespace ns)
    {
        XDocument spec = Load(OpenEhrXml.SerializeToUtf8Bytes(resource, ns));
        XElement source = Load(OpenEhrXml.SerializeToUtf8Bytes(status, ns)).Root!;
        XElement target = spec.Root!.Element(source.Name.Namespace + EhrStatusProperty)
            ?? throw new InvalidOperationException("The EHR resource has no ehr_status element.");
        target.ReplaceAll(source.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration), source.Nodes());

        using MemoryStream buffer = new();
        using (XmlWriter writer = XmlWriter.Create(buffer, XmlSettings))
        {
            spec.Save(writer);
        }

        return buffer.ToArray();
    }

    // The document is this server's own serializer output, so it is trusted and has no DTD.
    private static XDocument Load(byte[] xml)
    {
        using MemoryStream stream = new(xml, writable: false);

        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    // The spec resource rewritten property by property, so every other property keeps its value and its place.
    private static byte[] WithEmbeddedStatus(Ehr resource, EhrStatus status)
    {
        using JsonDocument spec = JsonDocument.Parse(OpenEhrJson.SerializeToUtf8Bytes(resource));
        ArrayBufferWriter<byte> buffer = new();
        using (Utf8JsonWriter writer = new(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in spec.RootElement.EnumerateObject())
            {
                if (property.NameEquals(EhrStatusProperty))
                {
                    writer.WritePropertyName(EhrStatusProperty);
                    OpenEhrJson.Serialize(writer, status);
                }
                else
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    // An EHR_STATUS cannot be deleted, and the committer sets its uid to the version's, so the data is the current status.
    private static EhrStatus CurrentStatus(EhrView ehr) =>
        ehr.EhrStatus.Data as EhrStatus
        ?? throw new InvalidOperationException($"EHR_STATUS version '{ehr.EhrStatus.Uid}' holds no EHR_STATUS; the store is inconsistent.");
}
