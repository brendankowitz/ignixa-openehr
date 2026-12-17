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
    /// <c>[predicate]</c> or <c>[predicate,'name']</c> (<c>'</c> and <c>\</c> escaped). A path longer than
    /// <see cref="ArchetypePath.MaxLength"/> is refused with <c>path-limit</c>; an accepted one is charged as text.
    /// </summary>
    public static string Child(string parent, string attribute, string? predicate, string? name, WebTemplateGenerationContext context)
    {
        var builder = new StringBuilder(parent, parent.Length + attribute.Length + (predicate?.Length ?? 0) + (name?.Length ?? 0) + 8);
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

        return context.ChargeText(path, path);
    }

    /// <summary>Returns a path this class built with its name predicates (<c>,'name'</c>) removed.</summary>
    public static string WithoutNames(string path)
    {
        if (!path.Contains(",'", StringComparison.Ordinal))
        {
            return path;
        }

        var builder = new StringBuilder(path.Length);
        for (var index = 0; index < path.Length; index++)
        {
            if (path[index] == ',' && index + 1 < path.Length && path[index + 1] == '\'')
            {
                index = ClosingQuote(path, index + 2);
                continue;
            }

            builder.Append(path[index]);
        }

        return builder.ToString();
    }

    private static int ClosingQuote(string path, int index)
    {
        while (path[index] != '\'')
        {
            index += path[index] == '\\' ? 2 : 1;
        }

        return index;
    }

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
