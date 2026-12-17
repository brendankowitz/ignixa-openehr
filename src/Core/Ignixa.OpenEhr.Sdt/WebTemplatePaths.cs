// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Builds web template aqlPaths (design C.4): canonical RM paths, collapsed levels included.</summary>
internal static class WebTemplatePaths
{
    /// <summary>
    /// Returns <paramref name="parent"/> extended by <paramref name="attribute"/> and, when given, the predicate
    /// <c>[predicate]</c> or <c>[predicate,'name']</c> (<c>'</c> and <c>\</c> escaped), with its name-free form. A
    /// predicate that <see cref="ArchetypePath"/> would not read back as the node id alone is refused with
    /// <c>invalid-node-id</c> at the attribute's path. A path longer than <see cref="ArchetypePath.MaxLength"/> is refused
    /// with <c>path-limit</c>; an accepted one is charged as text.
    /// </summary>
    public static WebTemplatePath Child(WebTemplatePath parent, string attribute, string? predicate, string? name, WebTemplateGenerationContext context)
    {
        if (predicate is not null && !IsWritable(predicate))
        {
            throw WebTemplateGenerationContext.Refusal(parent.Text + "/" + attribute, WebTemplateIssueCodes.InvalidNodeId, WebTemplateIssueCodes.InvalidNodeIdMessage);
        }

        var builder = new StringBuilder(parent.Text, parent.Text.Length + attribute.Length + (predicate?.Length ?? 0) + (name?.Length ?? 0) + 8);
        builder.Append('/').Append(attribute);
        if (predicate is not null)
        {
            builder.Append('[').Append(predicate);
            if (name is not null)
            {
                builder.Append(",'");
                AppendEscaped(builder, name);
                builder.Append('\'');
            }

            builder.Append(']');
        }

        var path = builder.ToString();
        if (path.Length > ArchetypePath.MaxLength)
        {
            throw WebTemplateGenerationContext.Refusal(path, WebTemplateIssueCodes.PathLimit, WebTemplateIssueCodes.PathLimitMessage);
        }

        context.ChargeText(path, path);
        var nameFree = name is null && !parent.HasNames
            ? path
            : string.Concat(parent.NameFree, "/", attribute, predicate is null ? string.Empty : "[" + predicate + "]");
        return new WebTemplatePath(path, nameFree);
    }

    /// <summary>
    /// Whether <paramref name="predicate"/> parses as a node id or archetype id and nothing more: <c>[</c>, <c>]</c>,
    /// <c>/</c>, <c>,</c> or <c>'</c> would end the predicate or the segment early, and other text is not an id.
    /// </summary>
    private static bool IsWritable(string predicate) =>
        ArchetypePath.TryParse("/a[" + predicate + "]", out var parsed)
        && parsed.Segments is [{ Predicates: [NodeIdPredicate nodeId] }]
        && nodeId.Value == predicate;

    private static void AppendEscaped(StringBuilder builder, string name)
    {
        foreach (var character in name)
        {
            if (character is '\'' or '\\')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }
    }
}
