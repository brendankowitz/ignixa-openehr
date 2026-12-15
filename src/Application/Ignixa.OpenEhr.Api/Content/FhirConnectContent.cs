// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.ContentNegotiation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.Content;

/// <summary>
/// The FHIR side of the FHIR Connect routes: the media types they consume and produce, and the FHIR version a request
/// body may assert. Their success answers are <see cref="FhirJsonResult"/> in the media type <see cref="ResponseContentType"/> chooses.
/// </summary>
internal static class FhirConnectContent
{
    /// <summary>The FHIR JSON media type; R4 also defines <c>application/json</c> as a FHIR JSON media type.</summary>
    public const string FhirJson = "application/fhir+json";

    /// <summary>The content type of a FHIR Connect success answer to a client that accepts <see cref="FhirJson"/>.</summary>
    public const string ContentType = "application/fhir+json; charset=utf-8";

    /// <summary>The fixed 415 message for a body that asserts a FHIR version other than R4; it never echoes the value.</summary>
    public const string UnsupportedFhirVersion = "The request content type names a FHIR version this server does not accept; only FHIR R4 (fhirVersion 4.0) is accepted.";

    private const string FhirVersionParameter = "fhirVersion";

    /// <summary>
    /// Whether the request's <c>Content-Type</c> asserts FHIR R4: true without a <c>fhirVersion</c> parameter (R4 is the
    /// server's default) and when every <c>fhirVersion</c> parameter is <c>4.0</c>, <c>4.0.0</c> or <c>4.0.1</c>, quoted
    /// or not. A content type that does not parse names no version; the endpoint's media types decide it.
    /// </summary>
    public static bool AssertsR4(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType))
        {
            return true;
        }

        return contentType.Parameters
            .Where(parameter => parameter.Name.Equals(FhirVersionParameter, StringComparison.OrdinalIgnoreCase))
            .All(parameter => IsR4(HeaderUtilities.RemoveQuotes(parameter.Value)));
    }

    /// <summary>
    /// The content type of a success answer to <paramref name="request"/>: <see cref="ContentType"/> when its
    /// <c>Accept</c> allows <see cref="FhirJson"/> (no <c>Accept</c> and <c>*/*</c> included), otherwise
    /// <c>application/json</c>, which FHIR R4 also defines as a JSON format; the bytes are the same either way. The media
    /// type filter has already answered 406 to a request that allows neither.
    /// </summary>
    public static string ResponseContentType(HttpRequest request) =>
        OpenEhrAccept.Allows(request, FhirJson) ? ContentType : OpenEhrJsonContent.ContentType;

    private static bool IsR4(StringSegment version) =>
        version.Equals("4.0", StringComparison.Ordinal)
        || version.Equals("4.0.0", StringComparison.Ordinal)
        || version.Equals("4.0.1", StringComparison.Ordinal);
}
