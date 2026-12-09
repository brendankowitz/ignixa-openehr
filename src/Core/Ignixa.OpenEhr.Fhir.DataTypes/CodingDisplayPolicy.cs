// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// Where the display of a DV_CODED_TEXT's defining coding comes from when the target is a FHIR CodeableConcept.
/// </summary>
/// <remarks>
/// A present, non-empty <c>defining_code.preferred_term</c> is always the display. A bare FHIR Coding target
/// already falls back to <c>DV_CODED_TEXT.value</c> under either policy, because a Coding has nowhere else to
/// keep the text. Mapping codings are never affected.
/// </remarks>
public enum CodingDisplayPolicy
{
    /// <summary>Only the preferred term is the display; without one the defining coding has no display.</summary>
    PreferredTermOnly,

    /// <summary>
    /// Without a preferred term, a non-empty <c>DV_CODED_TEXT.value</c> is also the defining coding's display.
    /// It stays in <c>CodeableConcept.text</c> too, so nothing is lost and nothing is reported; converting back
    /// reads that display as <c>preferred_term</c>.
    /// </summary>
    FallbackToValue,
}
