// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Queries;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// The <c>200</c> answer of the AQL endpoints: the RESULT_SET <see cref="AqlResultSetJson"/> writes, with the meta only
/// the Api knows added at the end of its <c>meta</c> object: <c>_href</c> (when given) and <c>_schema_version</c>
/// (<see cref="SchemaVersion"/>). <see cref="AqlResultSetJson"/> leaves both to the Api and takes no extra members, so
/// the extras are written by a second writer with the same options and spliced in before the meta's closing brace;
/// both parts are complete JSON from <see cref="Utf8JsonWriter"/>, so the result is too.
/// </summary>
internal static class AqlResultSetContent
{
    /// <summary>
    /// The meta <c>_schema_version</c>: "the version of the specification defining the serialized object", the RESULT_SET
    /// of ITS-REST, whose release this server implements (<c>restapi_specs_version</c> in <c>OPTIONS /</c>).
    /// </summary>
    public const string SchemaVersion = "1.1.0";

    /// <summary>A <c>200</c> with <paramref name="resultSet"/> as canonical JSON and the meta extras.</summary>
    /// <exception cref="InvalidOperationException">A cell cannot be written (see <see cref="AqlResultSetJson.Write"/>).</exception>
    public static IResult Result(AqlResultSet resultSet, string? href)
    {
        ArgumentNullException.ThrowIfNull(resultSet);

        ReadOnlyMemory<byte> written = Write(writer => AqlResultSetJson.Write(writer, resultSet));
        ReadOnlyMemory<byte> extras = Write(writer =>
        {
            writer.WriteStartObject();
            if (href is not null)
            {
                writer.WriteString("_href", href);
            }

            writer.WriteString("_schema_version", SchemaVersion);
            writer.WriteEndObject();
        });

        // The members of the extras object, without its braces, go before the meta's closing brace.
        ReadOnlySpan<byte> members = extras.Span[1..^1];
        (int metaEnd, bool metaHasMembers) = MetaEnd(written.Span);
        int separator = metaHasMembers ? 1 : 0;
        byte[] body = new byte[written.Length + separator + members.Length];
        written.Span[..metaEnd].CopyTo(body);
        if (metaHasMembers)
        {
            body[metaEnd] = (byte)',';
        }

        members.CopyTo(body.AsSpan(metaEnd + separator));
        written.Span[metaEnd..].CopyTo(body.AsSpan(metaEnd + separator + members.Length));

        return new OpenEhrBytesResult(body, OpenEhrJsonContent.ContentType, StatusCodes.Status200OK);
    }

    private static ReadOnlyMemory<byte> Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        return buffer.WrittenMemory;
    }

    // The index of the closing brace of the root's first member, "meta", and whether that object has members.
    private static (int Index, bool HasMembers) MetaEnd(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        bool isMeta = reader.Read() && reader.TokenType == JsonTokenType.StartObject
            && reader.Read() && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("meta"u8)
            && reader.Read() && reader.TokenType == JsonTokenType.StartObject;
        if (!isMeta)
        {
            throw new InvalidOperationException("The RESULT_SET does not start with its meta object.");
        }

        bool hasMembers = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            hasMembers = true;
            reader.Read();
            reader.Skip();
        }

        return ((int)reader.TokenStartIndex, hasMembers);
    }
}
