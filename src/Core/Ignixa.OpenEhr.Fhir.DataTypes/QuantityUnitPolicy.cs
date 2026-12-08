// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Where FHIR <c>Quantity.unit</c> (the human-readable unit) comes from, for Quantity, SimpleQuantity and Range
/// bounds. Money is not affected: it carries a display name in the <c>rendered-value</c> extension only.
/// </summary>
public enum QuantityUnitPolicy
{
    /// <summary>Only <c>units_display_name</c> is the unit; without one no <c>unit</c> is written.</summary>
    DisplayNameOnly,

    /// <summary>
    /// When <c>units_display_name</c> is absent or blank, the coded <c>units</c> is also the unit. It stays in
    /// <c>code</c> too, so nothing is lost and nothing is reported; converting back reads that unit as
    /// <c>units_display_name</c>.
    /// </summary>
    FallbackToUnits,
}
