// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>One <c>ITEM_TAG</c> as the server returns it: the tag and the object it is on.</summary>
public sealed class OpenEhrItemTag
{
    private OpenEhrItemTag(JsonElement obj)
    {
        Key = RestJson.RequiredString(obj, "key");
        Value = RestJson.OptionalString(obj, "value");
        TargetPath = RestJson.OptionalString(obj, "target_path");
        Target = OpenEhrObjectReference.Parse(obj, "target");
        OwnerId = OpenEhrObjectReference.Parse(obj, "owner_id");
    }

    /// <summary>The tag's key. Keys are case-sensitive.</summary>
    public string Key { get; }

    /// <summary>The tag's value, or null when it has none.</summary>
    public string? Value { get; }

    /// <summary>A path within the target the tag is about (<c>target_path</c>), or null when it tags the target as a whole.</summary>
    public string? TargetPath { get; }

    /// <summary>The tagged object: a versioned object (<c>HIER_OBJECT_ID</c>) or one version of it (<c>OBJECT_VERSION_ID</c>).</summary>
    public OpenEhrObjectReference Target { get; }

    /// <summary>The EHR that owns <see cref="Target"/>.</summary>
    public OpenEhrObjectReference OwnerId { get; }

    internal static IReadOnlyList<OpenEhrItemTag> ParseList(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return [.. RestJson.Array(document.RootElement, "the item tag list").EnumerateArray().Select(e => new OpenEhrItemTag(RestJson.Object(e, "an item tag")))];
    }
}
