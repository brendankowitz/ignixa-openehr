// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>One typed value for a FHIR → openEHR target.</summary>
/// <param name="Target">
/// The target: a leaf, a managed field, or an occurrence that takes a value (an ELEMENT, whose <c>value</c> it fills,
/// or an event, whose <c>time</c> a <c>DV_DATE_TIME</c> fills).
/// </param>
/// <param name="Value">
/// A whole RM value, typically from the data-type converter. The plan keeps the reference until the build, which copies
/// it; keep it unchanged until then.
/// </param>
internal sealed record OpenEhrWrite(OpenEhrTarget Target, object Value)
{
    /// <summary>
    /// Whether the value was converted from FHIR in this conversion, so that admission projects it onto the members its
    /// template constraint declares (DECISION p11-value-projection). Caller and manual values are never projected.
    /// </summary>
    public bool Projectable { get; init; }

    /// <summary>The value-free FHIR path of the source value, for the issues of its projection.</summary>
    public string? FhirPath { get; init; }

    /// <summary>
    /// The source entity the value names, when two equal values may still name different things (a mapped party's
    /// resolved resource, whose normalized <c>{type}/{id}</c> two entries at different REST bases can share). Compared by
    /// equality at a singleton: an equal value from a different source entity is a conflict, not a merge. Null for an
    /// ordinary value, whose RM value is its whole meaning.
    /// </summary>
    public object? SourceIdentity { get; init; }
}
