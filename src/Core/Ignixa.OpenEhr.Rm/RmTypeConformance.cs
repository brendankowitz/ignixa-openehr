// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// RM type conformance that compares generic arguments by conformance, for callers outside this assembly
/// (template-constraint checks). <see cref="RmTypeInfo.Conforms"/> compares generic arguments by name.
/// </summary>
public static class RmTypeConformance
{
    /// <summary>
    /// Whether instances of <paramref name="type"/> conform to the RM type named <paramref name="rmTypeName"/>
    /// (whitespace-insensitive): the type or one of its ancestors has that generic name, and its generic
    /// arguments, if the name has any, conform covariantly, so <c>DV_INTERVAL&lt;DV_QUANTITY&gt;</c> conforms to
    /// <c>DV_INTERVAL&lt;DV_ORDERED&gt;</c> and to <c>DV_INTERVAL</c> but not to <c>DV_INTERVAL&lt;DV_COUNT&gt;</c>.
    /// Every type conforms to <c>Any</c>. Malformed type names return <see langword="false"/>.
    /// </summary>
    public static bool ConformsTo(RmTypeInfo type, string rmTypeName)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(rmTypeName);
        var normalized = RmTypeNames.Normalize(rmTypeName);
        return IsWellFormed(normalized) && RmConformance.ConformsTo(type, normalized);
    }

    private static bool IsWellFormed(string name)
    {
        var depth = 0;
        var needsName = true;
        var canOpenArguments = false;
        foreach (var character in name)
        {
            switch (character)
            {
                case '<' when canOpenArguments:
                    depth++;
                    needsName = true;
                    canOpenArguments = false;
                    break;
                case ',' when depth > 0 && !needsName:
                    needsName = true;
                    canOpenArguments = false;
                    break;
                case '>' when depth > 0 && !needsName:
                    depth--;
                    canOpenArguments = false;
                    break;
                case >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '_' when needsName || canOpenArguments:
                case >= '0' and <= '9' when canOpenArguments:
                    needsName = false;
                    canOpenArguments = true;
                    break;
                default:
                    return false;
            }
        }

        return !needsName && depth == 0;
    }
}
