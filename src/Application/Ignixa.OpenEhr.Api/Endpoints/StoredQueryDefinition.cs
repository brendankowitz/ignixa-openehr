// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Application.Queries;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>One ITS-REST stored query definition, as returned by both definition reads.</summary>
internal sealed record StoredQueryDefinition(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("saved")] DateTimeOffset Saved,
    [property: JsonPropertyName("q")] string Q)
{
    public static StoredQueryDefinition From(StoredQueryView view) =>
        new(view.Name, view.Type, view.Version, view.Saved, view.Q);
}
