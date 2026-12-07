// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>An integer constraint (AOM <c>C_INTEGER</c>).</summary>
/// <param name="List">The allowed values, in document order; empty when not a list constraint.</param>
/// <param name="Range">The allowed range, or <see langword="null"/>.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public sealed record CInteger(IReadOnlyList<int> List, Interval<int>? Range, int? AssumedValue) : CPrimitive;
