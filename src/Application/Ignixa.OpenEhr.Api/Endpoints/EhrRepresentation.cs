// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>
/// The EHR resource answer: the spec's resource (<see cref="OpenEhrRmResources.Ehr"/>) or, with
/// <see cref="OpenEhrCompatibilityOptions.EmbedEhrStatusInEhr"/>, the same resource with the current EHR_STATUS in place of
/// its <c>ehr_status</c> OBJECT_REF. The generated RM <see cref="Ehr"/> types <c>ehr_status</c> as an OBJECT_REF, so the
/// embedded form is composed as JSON.
/// </summary>
internal static class EhrRepresentation
{
    private const string EhrStatusProperty = "ehr_status";

    // OpenEhrJson's own escaping, so the composed body writes every string as the spec resource does.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A response with <paramref name="statusCode"/> whose body is the EHR resource of <paramref name="ehr"/>.</summary>
    /// <exception cref="InvalidOperationException">
    /// The status is to be embedded and the latest EHR_STATUS version holds no EHR_STATUS: the store is inconsistent.
    /// </exception>
    public static IResult Result(EhrView ehr, OpenEhrCompatibilityOptions compatibility, int statusCode = StatusCodes.Status200OK)
    {
        Ehr resource = OpenEhrRmResources.Ehr(ehr);

        return compatibility.EmbedEhrStatusInEhr
            ? new OpenEhrBytesResult(WithEmbeddedStatus(resource, CurrentStatus(ehr)), OpenEhrJsonContent.ContentType, statusCode)
            : OpenEhrJsonContent.Result(resource, statusCode);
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
