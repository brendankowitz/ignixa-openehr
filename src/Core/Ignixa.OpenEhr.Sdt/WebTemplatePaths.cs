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
    /// <c>[predicate]</c> or <c>[predicate,'name']</c> (<c>'</c> and <c>\</c> escaped), with its name-free form. A path
    /// longer than <see cref="ArchetypePath.MaxLength"/> is refused with <c>path-limit</c> before anything is built: its
    /// length is counted first, escapes included, and counting stops once it is past the limit. A predicate that
    /// <see cref="ArchetypePath"/> would not read back as the node id alone is then refused with <c>invalid-node-id</c>
    /// at the attribute's path. An accepted path, at most <see cref="ArchetypePath.MaxLength"/> long, is built and charged as text.
    /// </summary>
    public static WebTemplatePath Child(WebTemplatePath parent, string attribute, string? predicate, string? name, WebTemplateGenerationContext context)
    {
        var length = Length(parent.Text, attribute, predicate, name);
        if (length > ArchetypePath.MaxLength)
        {
            // Only the part of the path an issue keeps is built, one character past it so that it is clipped.
            throw WebTemplateGenerationContext.Refusal(
                Build(parent.Text, attribute, predicate, name, WebTemplateIssue.MaxPathLength + 1), WebTemplateIssueCodes.PathLimit, WebTemplateIssueCodes.PathLimitMessage);
        }

        if (predicate is not null && !IsWritable(predicate))
        {
            throw WebTemplateGenerationContext.Refusal(parent.Text + "/" + attribute, WebTemplateIssueCodes.InvalidNodeId, WebTemplateIssueCodes.InvalidNodeIdMessage);
        }

        var path = Build(parent.Text, attribute, predicate, name, (int)length);
        context.ChargeText(path, path);
        var nameFree = name is null && !parent.HasNames
            ? path
            : string.Concat(parent.NameFree, "/", attribute, predicate is null ? string.Empty : "[" + predicate + "]");
        return new WebTemplatePath(path, nameFree);
    }

    /// <summary>
    /// Returns the length of the child path, escapes included, without building it; once the count passes
    /// <see cref="ArchetypePath.MaxLength"/> the rest of the name is not read and the count returned is past the limit.
    /// </summary>
    private static long Length(string parent, string attribute, string? predicate, string? name)
    {
        var length = parent.Length + 1L + attribute.Length;
        if (predicate is null)
        {
            return length;
        }

        length += predicate.Length + 2L;
        if (name is null)
        {
            return length;
        }

        length += 3;
        foreach (var character in name)
        {
            if (length > ArchetypePath.MaxLength)
            {
                break;
            }

            length += character is '\'' or '\\' ? 2 : 1;
        }

        return length;
    }

    /// <summary>Builds the child path, or its first <paramref name="limit"/> characters (one more when the limit splits an escape).</summary>
    private static string Build(string parent, string attribute, string? predicate, string? name, int limit)
    {
        var builder = new StringBuilder(limit + 1);
        Append(builder, parent, limit);
        Append(builder, "/", limit);
        Append(builder, attribute, limit);
        if (predicate is not null)
        {
            Append(builder, "[", limit);
            Append(builder, predicate, limit);
            if (name is not null)
            {
                Append(builder, ",'", limit);
                AppendEscaped(builder, name, limit);
                Append(builder, "'", limit);
            }

            Append(builder, "]", limit);
        }

        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string text, int limit) =>
        builder.Append(text.AsSpan(0, Math.Clamp(limit - builder.Length, 0, text.Length)));

    private static void AppendEscaped(StringBuilder builder, string name, int limit)
    {
        foreach (var character in name)
        {
            if (builder.Length >= limit)
            {
                return;
            }

            if (character is '\'' or '\\')
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }
    }

    /// <summary>
    /// Whether <paramref name="predicate"/> parses as a node id or archetype id and nothing more: <c>[</c>, <c>]</c>,
    /// <c>/</c>, <c>,</c> or <c>'</c> would end the predicate or the segment early, and other text is not an id.
    /// </summary>
    private static bool IsWritable(string predicate) =>
        ArchetypePath.TryParse("/a[" + predicate + "]", out var parsed)
        && parsed.Segments is [{ Predicates: [NodeIdPredicate nodeId] }]
        && nodeId.Value == predicate;
}
