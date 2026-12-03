// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.ContentNegotiation;

/// <summary>
/// The media types an endpoint consumes and produces. Endpoints without this metadata use
/// <see cref="Default"/> (<c>application/json</c> both ways).
/// </summary>
/// <param name="Consumes">Request content types the endpoint accepts.</param>
/// <param name="Produces">Response content types the endpoint can return.</param>
public sealed record OpenEhrMediaTypesMetadata(IReadOnlyList<string> Consumes, IReadOnlyList<string> Produces)
{
    /// <summary>Gets the default: JSON in, JSON out.</summary>
    public static OpenEhrMediaTypesMetadata Default { get; } = new(["application/json"], ["application/json"]);
}
