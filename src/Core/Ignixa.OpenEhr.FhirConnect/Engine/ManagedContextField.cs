// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// A field the composition builder takes from <c>ConstructionContext</c> rather than from a write. A mapped value for it
/// replaces the caller's value in the context the composition is built with (DECISION D4: a mapped value wins).
/// </summary>
internal enum ManagedContextField
{
    /// <summary><c>/composer</c>, a <c>PARTY_PROXY</c>.</summary>
    Composer,

    /// <summary><c>/language</c>, a <c>CODE_PHRASE</c>.</summary>
    Language,

    /// <summary><c>/territory</c>, a <c>CODE_PHRASE</c>.</summary>
    Territory,

    /// <summary><c>/category</c>, a <c>DV_CODED_TEXT</c>.</summary>
    Category,

    /// <summary><c>/context/start_time</c>, a <c>DV_DATE_TIME</c>.</summary>
    StartTime,

    /// <summary><c>/context/setting</c>, a <c>DV_CODED_TEXT</c>.</summary>
    Setting,

    /// <summary><c>/context/health_care_facility</c>, a <c>PARTY_IDENTIFIED</c>.</summary>
    HealthCareFacility,
}
