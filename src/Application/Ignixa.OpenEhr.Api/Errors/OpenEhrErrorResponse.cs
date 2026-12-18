// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace Ignixa.OpenEhr.Api.Errors;

/// <summary>An openEHR REST API error body (ITS-REST overview, "HTTP status codes").</summary>
/// <param name="Message">Human-readable summary; never carries exception details.</param>
/// <param name="Code">The error code; defaults to the HTTP status code.</param>
/// <param name="Errors">Detailed error items; empty when there are none.</param>
public sealed record OpenEhrErrorResponse(
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("errors")] IReadOnlyList<OpenEhrErrorItem> Errors)
{
    /// <summary>The name of a reported AQL feature, omitted when none is known.</summary>
    [JsonPropertyName("unsupportedFeature")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UnsupportedFeature { get; internal init; }
}
