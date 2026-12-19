// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>
/// The media types an endpoint consumes and produces. Endpoints without this metadata use
/// <see cref="Default"/> (<c>application/json</c> both ways). Every media type must be a concrete <c>type/subtype</c>
/// without wildcards or parameters, so a mapping mistake fails when the endpoint is mapped, not on a request.
/// </summary>
public sealed class OpenEhrMediaTypesMetadata
{
    /// <summary>Initializes a new instance of the <see cref="OpenEhrMediaTypesMetadata"/> class.</summary>
    /// <param name="consumes">Request content types the endpoint accepts; empty for an endpoint that takes no body.</param>
    /// <param name="produces">Response content types the endpoint can return; at least one.</param>
    /// <exception cref="ArgumentException">
    /// A media type is not a concrete <c>type/subtype</c>, or <paramref name="produces"/> is empty (no <c>Accept</c> could
    /// ever match, so every request would be 406).
    /// </exception>
    public OpenEhrMediaTypesMetadata(IReadOnlyList<string> consumes, IReadOnlyList<string> produces)
        : this(consumes, produces, hasRepresentation: true)
    {
    }

    private OpenEhrMediaTypesMetadata(IReadOnlyList<string> consumes, IReadOnlyList<string> produces, bool hasRepresentation)
    {
        Consumes = Validate(consumes, nameof(consumes));
        Produces = Validate(produces, nameof(produces));
        if (hasRepresentation && Produces.Count == 0)
        {
            throw new ArgumentException("An endpoint produces at least one media type.", nameof(produces));
        }
    }

    /// <summary>Gets the default: JSON in, JSON out.</summary>
    public static OpenEhrMediaTypesMetadata Default { get; } = new(["application/json"], ["application/json"]);

    /// <summary>Gets the request content types the endpoint accepts.</summary>
    public IReadOnlyList<string> Consumes { get; }

    /// <summary>
    /// Gets the response content types the endpoint can return; empty only for an endpoint without representation
    /// (<see cref="WithoutRepresentation"/>).
    /// </summary>
    public IReadOnlyList<string> Produces { get; }

    // This write produces a body only when the client asks for the full representation.
    internal bool AcceptOnlyForReturnRepresentation { get; init; }

    /// <summary>
    /// The media types of an endpoint whose success answer has no representation (a <c>DELETE</c>'s 204): it produces
    /// nothing, so <c>Accept</c> is not checked. Its error bodies are JSON, as every error body is.
    /// </summary>
    /// <param name="consumes">Request content types the endpoint accepts; empty for an endpoint that takes no body.</param>
    /// <exception cref="ArgumentException">A media type is not a concrete <c>type/subtype</c>.</exception>
    public static OpenEhrMediaTypesMetadata WithoutRepresentation(IReadOnlyList<string> consumes) => new(consumes, [], hasRepresentation: false);

    private static string[] Validate(IReadOnlyList<string> mediaTypes, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(mediaTypes, parameterName);

        foreach (string mediaType in mediaTypes)
        {
            if (!IsConcrete(mediaType))
            {
                throw new ArgumentException(
                    $"'{mediaType}' is not a concrete media type; use type/subtype without wildcards or parameters.",
                    parameterName);
            }
        }

        return [.. mediaTypes];
    }

    private static bool IsConcrete(string? mediaType) =>
        MediaTypeHeaderValue.TryParse(mediaType, out MediaTypeHeaderValue? parsed)
        && !parsed.MatchesAllTypes
        && !parsed.MatchesAllSubTypes
        && !parsed.Type.Equals("*", StringComparison.Ordinal)
        && parsed.Parameters.Count == 0
        && string.Equals(parsed.MediaType.Value, mediaType, StringComparison.Ordinal);
}
