// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// What a <see cref="FhirConnectIssue"/> is about, so a caller can tell a configuration diagnostic from a loss of source
/// data without knowing every code (DECISION F-11.10a, F130). A code alone does not say it: an <c>unsupported-construct</c>
/// can be a target the template never declares or a party reference to a resource of the wrong type. The result's
/// fidelity stays the aggregate of every issue; the category says where each one comes from.
/// </summary>
public enum FhirConnectIssueCategory
{
    /// <summary>
    /// Not classified: the issues of the openEHR → FHIR direction (<see cref="FhirConnectEngine.ToFhir"/>) in v0.1, except
    /// <see cref="FhirConnectIssueCodes.AmbiguousTemplate"/>, which is <see cref="Configuration"/> in both directions.
    /// </summary>
    Unclassified = 0,

    /// <summary>
    /// The mappings, the operational template or the call's own arguments, not the source: every load issue, an
    /// engine-level fatal such as an unknown template or a construction context for another template, and every mapping,
    /// target or constant that no source can satisfy (a target the template does not declare, a misspelt path, a
    /// construct v0.1 does not execute, a FHIRPath read outside the dialect or naming an undefined element). It is
    /// reported for any source that reaches the mapping and says nothing about the source's own content; source content
    /// left unconverted because of it is reported apart, as <see cref="SourceData"/> (<c>unmapped-source</c>).
    /// </summary>
    Configuration = 1,

    /// <summary>
    /// The supplied source: content that was not carried (uncovered, a value that does not convert, fit its template
    /// node or agree with a value already mapped, an unresolved reference, a resource withheld for its security label,
    /// a source not admitted as R4 JSON) or was carried with a loss (a converter warning, a dropped undeclared member),
    /// and a composition built from it that the builder or template validation rejects.
    /// </summary>
    SourceData = 2,

    /// <summary>
    /// A per-call bound on size, nesting, work, references or listed issues stopped a read, the plan or the issue list
    /// (<c>input-limit</c>, <c>mapping-limit</c>, a <c>mapping-skipped</c> frame past MaxDepth, and the final gate's
    /// <c>template-constraint</c> when template validation finds more than its diagnostic limit lets it list); what lies
    /// past it is not converted or not listed.
    /// </summary>
    Limit = 3,
}
