// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The outcome of writing one value: the fields of its primary form, each populated member emitted or re-derived
/// identically on read, with typed fragments only at sub-slots whose member the fields cannot carry; or
/// <see cref="RequiresFragment"/>, when a member of the value itself cannot be carried and the caller must choose the
/// smallest legal fragment at this slot (or refuse <c>unrepresentable</c> where none is legal).
/// </summary>
internal sealed class SdtValueEmission
{
    private SdtValueEmission(bool requiresFragment, ImmutableArray<SdtValueField> fields)
    {
        RequiresFragment = requiresFragment;
        Fields = fields;
    }

    /// <summary>Gets the emission of a value that only a fragment can carry.</summary>
    public static SdtValueEmission Fragment { get; } = new(true, []);

    /// <summary>Gets a value indicating whether the value needs a fragment at its slot; <see cref="Fields"/> is then empty.</summary>
    public bool RequiresFragment { get; }

    /// <summary>Gets the emitted fields in descriptor order.</summary>
    public ImmutableArray<SdtValueField> Fields { get; }

    public static SdtValueEmission Of(ImmutableArray<SdtValueField> fields) => new(false, fields);
}
