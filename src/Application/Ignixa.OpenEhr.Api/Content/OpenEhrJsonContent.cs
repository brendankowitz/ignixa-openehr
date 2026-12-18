// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// Reads and writes openEHR canonical JSON request and response bodies through <see cref="OpenEhrJson"/>.
/// </summary>
public static partial class OpenEhrJsonContent
{
    /// <summary>The content type of every canonical JSON response.</summary>
    public const string ContentType = "application/json; charset=utf-8";

    internal const int MaxReportedPathLength = 256;

    /// <summary>
    /// Reads the request body as canonical JSON whose static type is <typeparamref name="T"/>, within the JSON body limit
    /// (<see cref="ReadBodyAsync"/>). A body that is not canonical JSON for <typeparamref name="T"/> (malformed JSON,
    /// another RM type, an unknown property, a wrong JSON kind) is <see cref="OpenEhrProblem.Invalid"/> with a fixed
    /// message and the location the serializer reports, as attribute names and list indices only (it stops before a Hash
    /// key, which is data), never a value.
    /// </summary>
    /// <exception cref="BadHttpRequestException">The body is over the JSON body limit: status 413.</exception>
    public static async Task<OpenEhrResult<T>> ReadAsync<T>(HttpRequest request, OpenEhrApiOptions options, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(request);

        return Deserialize<T>(await ReadBodyAsync(request, options, cancellationToken));
    }

    /// <summary>
    /// Reads an optional request body as <see cref="ReadAsync{T}"/> does; null when the body is empty (no bytes at all,
    /// so whitespace is a body, and not canonical JSON).
    /// </summary>
    /// <exception cref="BadHttpRequestException">As for <see cref="ReadAsync{T}"/>.</exception>
    public static async Task<OpenEhrResult<T>?> ReadOptionalAsync<T>(HttpRequest request, OpenEhrApiOptions options, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(request);

        byte[] body = await ReadBodyAsync(request, options, cancellationToken);

        return body.Length == 0 ? null : Deserialize<T>(body);
    }

    /// <summary>A response with <paramref name="statusCode"/> whose body is <paramref name="rmObject"/> as canonical JSON.</summary>
    /// <exception cref="OpenEhrJsonException"><paramref name="rmObject"/> has no canonical JSON form.</exception>
    public static IResult Result(object rmObject, int statusCode = StatusCodes.Status200OK)
    {
        ArgumentNullException.ThrowIfNull(rmObject);

        return new OpenEhrBytesResult(OpenEhrJson.SerializeToUtf8Bytes(rmObject), ContentType, statusCode);
    }

    /// <summary>
    /// Reads the request body as bytes within the JSON body limit, for every RM request body (an RM object in canonical
    /// JSON or canonical XML, or a CONTRIBUTION envelope). The limit is <see cref="OpenEhrApiOptions.MaxJsonBodyBytes"/>, or the server's request body
    /// limit (<see cref="IHttpMaxRequestBodySizeFeature"/>) when the server reports a lower one; a missing feature or a
    /// limit that is off leaves the JSON limit, so it holds on every host and whatever the server allows template uploads.
    /// The limit is applied before anything is buffered (<see cref="OpenEhrRequestBody.ReadAsync"/>).
    /// </summary>
    /// <exception cref="BadHttpRequestException">
    /// The body is over the limit: status 413, as the server reports its own limit, so the answer is the same whichever
    /// limit applies.
    /// </exception>
    internal static async Task<byte[]> ReadBodyAsync(HttpRequest request, OpenEhrApiOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        long limit = options.MaxJsonBodyBytes;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize is long serverLimit)
        {
            limit = Math.Min(limit, serverLimit);
        }

        return await OpenEhrRequestBody.ReadAsync(request, limit, cancellationToken)
            ?? throw new BadHttpRequestException("The request body is larger than the server accepts.", StatusCodes.Status413PayloadTooLarge);
    }

    /// <summary>
    /// The problem for a body that is not canonical JSON for <paramref name="rmTypeName"/>: a fixed message and the
    /// location <paramref name="jsonPath"/> names (a JSONPath from <c>$</c>), as attribute names and list indices only,
    /// never a value.
    /// </summary>
    internal static OpenEhrProblem.Invalid NotCanonical(string rmTypeName, string jsonPath) =>
        new([$"The request body is not canonical JSON for a {rmTypeName} (at {SafePath(jsonPath)})."]);

    private static OpenEhrResult<T> Deserialize<T>(byte[] body)
        where T : class
    {
        try
        {
            return OpenEhrJson.Deserialize<T>(body);
        }
        catch (OpenEhrJsonException exception)
        {
            return NotCanonical(RmTypeName<T>(), exception.JsonPath);
        }
    }

    internal static string RmTypeName<T>() =>
        RmTypeRegistry.TryGetByClrType(typeof(T), out RmTypeInfo? info) ? info.RmName : typeof(T).Name;

    // $.content[0].name becomes /content[0]/name and $ becomes /, like the Application's validation paths.
    private static string SafePath(string jsonPath)
    {
        string names = SafePathPrefix().Match(jsonPath).Value;
        string path = names.Length <= 1 ? "/" : names[1..].Replace('.', '/');
        if (path.Length <= MaxReportedPathLength)
        {
            return path;
        }

        int cut = path.LastIndexOfAny(['/', '['], MaxReportedPathLength);

        return cut <= 0 ? "/" : path[..cut];
    }

    [GeneratedRegex(@"\A\$(?:\.[A-Za-z_][A-Za-z0-9_]*|\[[0-9]+\])*", RegexOptions.CultureInvariant)]
    private static partial Regex SafePathPrefix();
}
