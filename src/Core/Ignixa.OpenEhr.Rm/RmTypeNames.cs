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
}
