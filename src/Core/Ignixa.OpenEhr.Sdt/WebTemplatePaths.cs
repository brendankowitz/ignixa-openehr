// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Builds every path the generator stages from template text (design C.4): web template aqlPaths, canonical RM paths
/// with removed levels included, and the paths issues are reported at. Each path is sized from its parts (parent path,
/// RM attribute, node id or archetype id, and escaped name) before any of it is built, and the form a site uses depends
/// on what the path is for:
/// <list type="bullet">
/// <item><see cref="Child"/>, a node's aqlPath: past <see cref="ArchetypePath.MaxLength"/> it is refused with <c>path-limit</c>.</item>
/// <item>
/// <see cref="Prefix"/>, an aqlPath's start staged before the node itself (its identity path): every aqlPath built on it is
/// at least as long, so past the limit it is refused with <c>path-limit</c> the same way, at the first step that stages it.
/// </item>
/// <item><see cref="Key"/>, a path matched against aqlPaths (a template default's): past the limit it can match no aqlPath, so it is not built.</item>
/// <item>
/// <see cref="Location"/>, a path that only locates an issue (a warning, or a refusal below a node): never refused, and built
/// only as far as <see cref="WebTemplateIssue"/> keeps it, one character past <see cref="WebTemplateIssue.MaxPathLength"/>,
/// which the issue clips exactly as it would the whole path.
/// </item>
/// </list>
/// A refusal builds only the location part of its path. So no path past <see cref="ArchetypePath.MaxLength"/> is ever built,
/// and no location past <see cref="LocationLength"/>. Template text reaches a path through no other concatenation; a path of
/// constants alone (<c>/name</c>) needs none of this.
/// </summary>
internal static class WebTemplatePaths
{
    /// <summary>The longest location built: one character past what an issue keeps, so that a longer path is still clipped.</summary>
    private const int LocationLength = WebTemplateIssue.MaxPathLength + 1;

    /// <summary>
    /// Returns <paramref name="parent"/> extended by <paramref name="attribute"/> and, when given, the predicate
    /// <c>[predicate]</c> or <c>[predicate,'name']</c> (<c>'</c> and <c>\</c> escaped), with its name-free form. A path
    /// longer than <see cref="ArchetypePath.MaxLength"/> is refused with <c>path-limit</c> before anything is built: its
    /// length is counted first, escapes included, and counting stops once it is past the limit. A predicate that
    /// <see cref="ArchetypePath"/> would not read back as the node id alone is then refused with <c>invalid-node-id</c>
    /// at the attribute's path. An accepted path, at most <see cref="ArchetypePath.MaxLength"/> long, is charged as text, then built.
    /// </summary>
    public static WebTemplatePath Child(WebTemplatePath parent, string attribute, string? predicate, string? name, WebTemplateGenerationContext context)
    {
        var length = Length(parent.Text, attribute, predicate, name);
        if (length > ArchetypePath.MaxLength)
        {
            throw PathLimit(parent.Text, attribute, predicate, name);
        }

        if (predicate is not null && !IsWritable(predicate))
        {
            throw WebTemplateGenerationContext.Refusal(Location(parent.Text, attribute), WebTemplateIssueCodes.InvalidNodeId, WebTemplateIssueCodes.InvalidNodeIdMessage);
        }

        // The path's text is reserved before it is built; a refusal builds only the part of it its issue keeps.
        if (!context.TryChargeTextLength(length))
        {
            throw WebTemplateGenerationContext.Refusal(
                Build(parent.Text, attribute, predicate, name, LocationLength), WebTemplateIssueCodes.TextLimit, WebTemplateIssueCodes.TextLimitMessage);
        }

        var path = Build(parent.Text, attribute, predicate, name, (int)length);
        if (name is null && !parent.HasNames)
        {
            return new WebTemplatePath(path, path);
        }

        // The name-free form is a copy of its own, not generated text: its work is paid before it is built.
        var nameFreeLength = Length(parent.NameFree, attribute, predicate, name: null);
        context.ChargeWork(1 + (int)(nameFreeLength / 1024), path);
        return new WebTemplatePath(path, Build(parent.NameFree, attribute, predicate, name: null, (int)nameFreeLength));
    }

    /// <summary>
    /// Returns <paramref name="parent"/> extended by <paramref name="attribute"/> and, when given, <c>[predicate]</c>: the
    /// start of the aqlPath of a node not yet built. Past <see cref="ArchetypePath.MaxLength"/> it is refused with
    /// <c>path-limit</c> before anything is built, as <see cref="Child"/> would refuse every path built on it. It is not
    /// generated text, but it copies the ancestor path every sibling shares (R40e C003): the copy is paid as work, one unit
    /// and one per whole KiB, before it is built, and a refusal is located at <paramref name="parent"/>.
    /// </summary>
    public static string Prefix(string parent, string attribute, string? predicate, WebTemplateGenerationContext context)
    {
        var length = Length(parent, attribute, predicate, name: null);
        if (length > ArchetypePath.MaxLength)
        {
            throw PathLimit(parent, attribute, predicate, name: null);
        }

        context.ChargeWork(1 + (int)(length / 1024), parent);
        return Build(parent, attribute, predicate, name: null, (int)length);
    }

    /// <summary>
    /// Returns <paramref name="parent"/> extended by <paramref name="attribute"/>, a path to match against aqlPaths, or
    /// <see langword="null"/> without building it when it is longer than <see cref="ArchetypePath.MaxLength"/>, as no aqlPath is.
    /// </summary>
    public static string? Key(ReadOnlySpan<char> parent, string attribute)
    {
        var length = Length(parent, attribute, predicate: null, name: null);
        return length > ArchetypePath.MaxLength ? null : Build(parent, attribute, predicate: null, name: null, (int)length);
    }

    /// <summary>
    /// Returns <paramref name="parent"/> extended by <paramref name="attribute"/> as an issue locates it: never refused, and
    /// built to at most <see cref="LocationLength"/> characters, which <see cref="WebTemplateIssue"/> clips to the same path
    /// as the whole one. Use it only where the path locates an issue. A location extended again with this method locates
    /// the same issue as the whole path extended would, as both begin with the same <see cref="LocationLength"/> characters.
    /// </summary>
    public static string Location(ReadOnlySpan<char> parent, string attribute) =>
        Build(parent, attribute, predicate: null, name: null, (int)Math.Min(Length(parent, attribute, predicate: null, name: null), LocationLength));

    /// <summary>Creates the <c>path-limit</c> refusal of the child path, building only its location part.</summary>
    private static WebTemplateGenerationException PathLimit(ReadOnlySpan<char> parent, string attribute, string? predicate, string? name) =>
        WebTemplateGenerationContext.Refusal(Build(parent, attribute, predicate, name, LocationLength), WebTemplateIssueCodes.PathLimit, WebTemplateIssueCodes.PathLimitMessage);

    /// <summary>
    /// Returns the length of the child path, escapes included, without building it; once the count passes
    /// <see cref="ArchetypePath.MaxLength"/> the rest of the name is not read and the count returned is past the limit.
    /// </summary>
    private static long Length(ReadOnlySpan<char> parent, string attribute, string? predicate, string? name)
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
    private static string Build(ReadOnlySpan<char> parent, string attribute, string? predicate, string? name, int limit)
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

    private static void Append(StringBuilder builder, ReadOnlySpan<char> text, int limit) =>
        builder.Append(text[..Math.Clamp(limit - builder.Length, 0, text.Length)]);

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
