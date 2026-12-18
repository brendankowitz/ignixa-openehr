// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Serialization;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Api.Endpoints;

/// <summary>The ITS-REST ITEM_TAG envelope and its two local object references.</summary>
internal sealed record ItemTagResponse(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Value,
    [property: JsonPropertyName("target_path"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetPath,
    [property: JsonPropertyName("target")] ItemTagResponse.Reference Target,
    [property: JsonPropertyName("owner_id")] ItemTagResponse.Reference OwnerId)
{
    public static ItemTagResponse From(ItemTagView tag) =>
        new(
            tag.Key,
            tag.Value,
            tag.TargetPath,
            new Reference(new Identifier(tag.Target.Contains("::", StringComparison.Ordinal) ? "OBJECT_VERSION_ID" : "HIER_OBJECT_ID", tag.Target),
                tag.TargetKind switch
                {
                    VersionedObjectKind.Composition => "COMPOSITION",
                    VersionedObjectKind.EhrStatus => "EHR_STATUS",
                    _ => throw new InvalidOperationException("The item tag target kind is not supported."),
                }),
            new Reference(new Identifier("HIER_OBJECT_ID", tag.OwnerId.ToString("D")), "EHR"));

    internal sealed record Reference(
        [property: JsonPropertyName("id")] Identifier Id,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("namespace")] string Namespace = "local");

    internal sealed record Identifier(
        [property: JsonPropertyName("_type")] string Type,
        [property: JsonPropertyName("value")] string Value);
}
