// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>One ADL 1.4 template: an entry of the template list, or what a tenant-admin replace or delete answers with.</summary>
public sealed class OpenEhrTemplateMetadata
{
    private OpenEhrTemplateMetadata(JsonElement obj)
    {
        TemplateId = RestJson.RequiredString(obj, "template_id");
        Version = RestJson.OptionalString(obj, "version");
        Concept = RestJson.OptionalString(obj, "concept");
        ArchetypeId = RestJson.OptionalString(obj, "archetype_id");
        CreatedTimestamp = RestJson.RequiredString(obj, "created_timestamp");
    }

    public string TemplateId { get; }

    public string? Version { get; }

    /// <summary>The template's concept; null when the server did not record one, and omitted from its response.</summary>
    public string? Concept { get; }

    /// <summary>The archetype id of the template's root; null when the server did not record one, and omitted from its response.</summary>
    public string? ArchetypeId { get; }

    /// <summary>The ISO 8601 timestamp exactly as the server sent it.</summary>
    public string CreatedTimestamp { get; }

    internal static OpenEhrTemplateMetadata Parse(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return new OpenEhrTemplateMetadata(RestJson.Object(document.RootElement, "a template entry"));
    }

    internal static IReadOnlyList<OpenEhrTemplateMetadata> ParseList(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return [.. RestJson.Array(document.RootElement, "the template list").EnumerateArray().Select(e => new OpenEhrTemplateMetadata(RestJson.Object(e, "a template entry")))];
    }
}
