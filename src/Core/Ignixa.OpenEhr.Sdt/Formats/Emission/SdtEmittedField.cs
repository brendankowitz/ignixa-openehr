// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using Ignixa.OpenEhr.Sdt.Formats.Values;

namespace Ignixa.OpenEhr.Sdt.Formats.Emission;

/// <summary>
/// One field the writer emits: the segments below the composition root as a key spells them (<c>minimal:0</c>,
/// <c>_link:0</c>, a descriptor's <c>_normal_range</c>), the suffix (<see langword="null"/> for the bare value, <c>raw</c>
/// for a fragment) and the value. <see cref="BareType"/> is the RM type of the value a bare field belongs to, which
/// decides whether STRUCTURED may carry it as <c>|value</c> beside other parts. <see cref="Path"/>, for a fragment
/// that replaces fields, is the innermost RM member those fields could not carry: where a fragment with no canonical form
/// is refused.
/// </summary>
internal sealed record SdtEmittedField(ImmutableArray<SdtValueStep> Steps, string? Suffix, SdtValueToken Value, string? BareType = null, SdtRmPathNode? Path = null);
