// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>One allowed unit of a <see cref="CDvQuantity"/> (openEHR profile <c>C_QUANTITY_ITEM</c>).</summary>
/// <param name="Units">The units, such as <c>mm[Hg]</c>.</param>
/// <param name="Magnitude">The allowed magnitude, or <see langword="null"/> when unconstrained.</param>
/// <param name="Precision">The allowed precision, or <see langword="null"/> when unconstrained.</param>
/// <param name="UnitsSystem">The optional units system.</param>
/// <param name="UnitsDisplayName">The optional units display name.</param>
public sealed record CQuantityItem(
    string Units,
    Interval<double>? Magnitude,
    Interval<int>? Precision,
    string? UnitsSystem,
    string? UnitsDisplayName);
