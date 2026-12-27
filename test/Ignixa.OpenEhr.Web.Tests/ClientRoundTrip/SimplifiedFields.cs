// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Client;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Reads and edits fields of FLAT and STRUCTURED compositions of <see cref="ClientFixtures.EvaluationTemplateId"/>, whose web
/// template tree id (the root of every FLAT key and the STRUCTURED root member) is the template id. A field is named as in FLAT
/// without the root, such as <c>composer|name</c> or <c>context/start_time</c>; in STRUCTURED each path segment is an array
/// whose first item is taken, and the suffix is a member of that item.
/// </summary>
internal static class SimplifiedFields
{
    private const string Root = ClientFixtures.EvaluationTemplateId;

    /// <summary>The <c>_uid</c> the server writes into a composition it answers: the version uid of the stored version.</summary>
    public static string? Uid(OpenEhrSimplifiedComposition composition) => Find(Parse(composition), composition.Format, "_uid")?.GetValue<string>();

    public static string? ComposerName(OpenEhrSimplifiedComposition composition) =>
        Find(Parse(composition), composition.Format, "composer|name")?.GetValue<string>();

    /// <summary>A copy of <paramref name="composition"/>, in its format, whose composer is named <paramref name="name"/>.</summary>
    public static OpenEhrSimplifiedComposition WithComposerName(OpenEhrSimplifiedComposition composition, string name)
    {
        JsonObject root = Parse(composition);
        if (composition.Format == OpenEhrSimplifiedFormat.Flat)
        {
            root[$"{Root}/composer|name"] = name;
        }
        else
        {
            Find(root, composition.Format, "composer")!.AsObject()["|name"] = name;
        }

        return OpenEhrSimplifiedComposition.FromJson(composition.Format, root.ToJsonString());
    }

    /// <summary>A copy of the FLAT <paramref name="flat"/> without every key of <paramref name="field"/> (with any suffix).</summary>
    public static OpenEhrSimplifiedComposition WithoutFlatField(OpenEhrSimplifiedComposition flat, string field)
    {
        flat.Format.ShouldBe(OpenEhrSimplifiedFormat.Flat);
        JsonObject root = Parse(flat);
        string key = $"{Root}/{field}";
        foreach (string name in root.Select(member => member.Key).Where(name => name == key || name.StartsWith(key + "|", StringComparison.Ordinal)).ToList())
        {
            root.Remove(name);
        }

        return OpenEhrSimplifiedComposition.FromJson(OpenEhrSimplifiedFormat.Flat, root.ToJsonString());
    }

    private static JsonObject Parse(OpenEhrSimplifiedComposition composition) => JsonNode.Parse(composition.ToJsonString())!.AsObject();

    private static JsonNode? Find(JsonObject root, OpenEhrSimplifiedFormat format, string field)
    {
        if (format == OpenEhrSimplifiedFormat.Flat)
        {
            return root[$"{Root}/{field}"];
        }

        int bar = field.IndexOf('|', StringComparison.Ordinal);
        JsonNode? node = root[Root];
        foreach (string segment in (bar < 0 ? field : field[..bar]).Split('/'))
        {
            node = node?[segment]?[0];
        }

        return bar < 0 ? node : node?[field[bar..]];
    }
}
