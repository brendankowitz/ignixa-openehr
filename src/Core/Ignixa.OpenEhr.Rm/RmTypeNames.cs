// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>Spelling rules for RM type names such as <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>.</summary>
internal static class RmTypeNames
{
    /// <summary>Removes all whitespace, so <c>DV_INTERVAL &lt; DV_QUANTITY &gt;</c> matches the canonical name.</summary>
    public static string Normalize(string rmTypeName) =>
        rmTypeName.Any(char.IsWhiteSpace) ? string.Concat(rmTypeName.Where(c => !char.IsWhiteSpace(c))) : rmTypeName;

    /// <summary>The name without generic arguments (<c>DV_INTERVAL</c> for <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c>).</summary>
    public static string GenericName(string rmTypeName)
    {
        var argumentsStart = rmTypeName.IndexOf('<', StringComparison.Ordinal);
        return argumentsStart < 0 ? rmTypeName : rmTypeName[..argumentsStart];
    }

    /// <summary>
    /// The top-level generic arguments of a normalized name (<c>[EVENT&lt;ITEM_TREE&gt;]</c> for
    /// <c>CITATION&lt;EVENT&lt;ITEM_TREE&gt;&gt;</c>); empty for a name without arguments.
    /// </summary>
    public static IReadOnlyList<string> Arguments(string rmTypeName)
    {
        var start = rmTypeName.IndexOf('<', StringComparison.Ordinal);
        if (start < 0 || !rmTypeName.EndsWith('>', StringComparison.Ordinal))
        {
            return [];
        }

        var arguments = new List<string>();
        var depth = 0;
        var from = start + 1;
        for (var i = from; i < rmTypeName.Length - 1; i++)
        {
            switch (rmTypeName[i])
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth--;
                    break;
                case ',' when depth == 0:
                    arguments.Add(rmTypeName[from..i]);
                    from = i + 1;
                    break;
            }
        }

        arguments.Add(rmTypeName[from..^1]);
        return arguments;
    }
}
