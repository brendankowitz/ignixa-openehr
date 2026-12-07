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
    /// Every type conforms to <c>Any</c>; a name the registry does not know is never conformed to otherwise.
    /// </summary>
    public static bool ConformsTo(RmTypeInfo type, string rmTypeName)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(rmTypeName);
        return RmConformance.ConformsTo(type, RmTypeNames.Normalize(rmTypeName));
    }
}
