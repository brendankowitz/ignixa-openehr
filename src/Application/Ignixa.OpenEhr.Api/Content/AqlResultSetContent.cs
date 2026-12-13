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
/// <remarks>
/// The result set is written once, into pooled segments, when the result executes: a cell that cannot be written
/// (see <see cref="AqlResultSetJson.Write"/>) then throws <see cref="InvalidOperationException"/> before anything is sent,
/// and the complete body gives the <c>Content-Length</c>. The body is then sent as the segments before the meta's end,
/// the extras and the remaining segments, without being copied into one array.
/// </remarks>
internal sealed class AqlResultSetContent : IResult
{
    /// <summary>
    /// The meta <c>_schema_version</c>: "the version of the specification defining the serialized object", the RESULT_SET
    /// of ITS-REST, whose release this server implements (<c>restapi_specs_version</c> in <c>OPTIONS /</c>).
    /// </summary>
    public const string SchemaVersion = "1.1.0";

    private readonly AqlResultSet _resultSet;
    private readonly string? _href;

    private AqlResultSetContent(AqlResultSet resultSet, string? href)
    {
        _resultSet = resultSet;
        _href = href;
    }

    /// <summary>A <c>200</c> with <paramref name="resultSet"/> as canonical JSON and the meta extras.</summary>
    public static IResult Result(AqlResultSet resultSet, string? href)
    {
        ArgumentNullException.ThrowIfNull(resultSet);

        return new AqlResultSetContent(resultSet, href);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">A cell cannot be written; nothing has been sent.</exception>
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        using var written = new PooledSegmentBufferWriter();
        using (var writer = new Utf8JsonWriter(written))
        {
            AqlResultSetJson.Write(writer, _resultSet);
        }

        ReadOnlySequence<byte> resultSet = written.WrittenSequence;
        (long metaEnd, bool metaHasMembers) = MetaEnd(resultSet);
        byte[] extras = ExtraMembers(separated: metaHasMembers);

        HttpResponse response = httpContext.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = OpenEhrJsonContent.ContentType;
        response.ContentLength = resultSet.Length + extras.Length;

        CancellationToken cancellationToken = httpContext.RequestAborted;
        await WriteAsync(response.Body, resultSet.Slice(0, metaEnd), cancellationToken);
        await response.Body.WriteAsync(extras, cancellationToken);
        await WriteAsync(response.Body, resultSet.Slice(metaEnd), cancellationToken);
    }

    private static async Task WriteAsync(Stream body, ReadOnlySequence<byte> part, CancellationToken cancellationToken)
    {
        foreach (ReadOnlyMemory<byte> segment in part)
        {
            await body.WriteAsync(segment, cancellationToken);
        }
    }

    // The index of the closing brace of the root's first member, "meta", and whether that object has members.
    private static (long Index, bool HasMembers) MetaEnd(ReadOnlySequence<byte> json)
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

        return (reader.TokenStartIndex, hasMembers);
    }

    // The extra meta members, without the braces of the object they are written in, led by a comma when they follow
    // other members.
    private byte[] ExtraMembers(bool separated)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            if (_href is not null)
            {
                writer.WriteString("_href", _href);
            }

            writer.WriteString("_schema_version", SchemaVersion);
            writer.WriteEndObject();
        }

        ReadOnlySpan<byte> members = buffer.WrittenSpan[1..^1];

        return separated ? [(byte)',', .. members] : members.ToArray();
    }
}
