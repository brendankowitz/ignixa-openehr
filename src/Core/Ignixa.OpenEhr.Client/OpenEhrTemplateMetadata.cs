// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>One entry of the ADL 1.4 template list.</summary>
public sealed class OpenEhrTemplateMetadata
{
    private OpenEhrTemplateMetadata(JsonElement obj)
    {
        TemplateId = RestJson.RequiredString(obj, "template_id");
        Version = RestJson.OptionalString(obj, "version");
        Concept = RestJson.RequiredString(obj, "concept");
        ArchetypeId = RestJson.RequiredString(obj, "archetype_id");
        CreatedTimestamp = RestJson.RequiredString(obj, "created_timestamp");
    }

    public string TemplateId { get; }

    public string? Version { get; }

    public string Concept { get; }

    public string ArchetypeId { get; }

    /// <summary>The ISO 8601 timestamp exactly as the server sent it.</summary>
    public string CreatedTimestamp { get; }

    internal static IReadOnlyList<OpenEhrTemplateMetadata> ParseList(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return [.. RestJson.Array(document.RootElement, "the template list").EnumerateArray().Select(e => new OpenEhrTemplateMetadata(RestJson.Object(e, "a template entry")))];
    }
}
