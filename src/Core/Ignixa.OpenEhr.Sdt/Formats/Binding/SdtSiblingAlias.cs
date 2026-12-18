// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>The outcome of resolving a second-sibling alias: the sibling it names, ambiguity, or nothing.</summary>
/// <param name="Node">The second sibling, when the alias resolves.</param>
/// <param name="IsAmbiguous">True when more than two siblings, or not the generated pair, share the base id.</param>
internal sealed record SdtSiblingAlias(WebTemplateNode? Node, bool IsAmbiguous)
{
    /// <summary>No sibling group matches the spelling.</summary>
    public static SdtSiblingAlias None { get; } = new(null, IsAmbiguous: false);
}
