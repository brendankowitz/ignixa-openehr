// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>Builds the sub-paths of emitted fields.</summary>
internal static class SdtValuePath
{
    /// <summary>Returns <paramref name="at"/> followed by one segment.</summary>
    public static ImmutableArray<SdtValueStep> Then(this ImmutableArray<SdtValueStep> at, string name, bool isRmAttribute, int? index = null) =>
        at.Add(new SdtValueStep(name, isRmAttribute, index));
}
