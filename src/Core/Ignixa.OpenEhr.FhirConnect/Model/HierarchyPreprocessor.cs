// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The preprocessor <c>hierarchy</c>: which paths are split, and how on each side.</summary>
/// <param name="With">The iterated paths (<c>hierarchy.with</c>).</param>
/// <param name="Fhir"><c>split.fhir</c>.</param>
/// <param name="OpenEhr"><c>split.openehr</c>.</param>
public sealed record HierarchyPreprocessor(WithClause With, HierarchySplit? Fhir, HierarchySplit? OpenEhr);
