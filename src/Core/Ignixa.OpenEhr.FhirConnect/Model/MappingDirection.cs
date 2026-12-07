// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>A <c>unidirectional</c> restriction (<c>fhir-&gt;openehr</c> or <c>openehr-&gt;fhir</c>, case-insensitive).</summary>
public enum MappingDirection
{
    /// <summary><c>fhir-&gt;openehr</c>: applied only when converting FHIR to openEHR.</summary>
    FhirToOpenEhr,

    /// <summary><c>openehr-&gt;fhir</c>: applied only when converting openEHR to FHIR.</summary>
    OpenEhrToFhir,
}
