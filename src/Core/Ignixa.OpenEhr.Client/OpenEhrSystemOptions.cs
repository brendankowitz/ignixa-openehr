// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>The server's self-description from <c>OPTIONS /</c>. Every field is optional in the specification.</summary>
public sealed class OpenEhrSystemOptions
{
    private OpenEhrSystemOptions(JsonElement obj)
    {
        Solution = RestJson.OptionalString(obj, "solution");
        SolutionVersion = RestJson.OptionalString(obj, "solution_version");
        Vendor = RestJson.OptionalString(obj, "vendor");
        RestApiSpecsVersion = RestJson.OptionalString(obj, "restapi_specs_version");
        ConformanceProfile = RestJson.OptionalString(obj, "conformance_profile");
        Endpoints = obj.TryGetProperty("endpoints", out JsonElement endpoints) && endpoints.ValueKind != JsonValueKind.Null
            ? [.. RestJson.Array(endpoints, "endpoints").EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? RestJson.StringValue(e) : throw new JsonException("Each endpoint must be a string."))]
            : [];
    }

    public string? Solution { get; }

    public string? SolutionVersion { get; }

    public string? Vendor { get; }

    public string? RestApiSpecsVersion { get; }

    public string? ConformanceProfile { get; }

    public IReadOnlyList<string> Endpoints { get; }

    internal static OpenEhrSystemOptions Parse(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return new OpenEhrSystemOptions(RestJson.Object(document.RootElement, "the system options"));
    }
}
