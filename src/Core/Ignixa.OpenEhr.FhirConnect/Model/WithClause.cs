// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>
/// The <c>with</c> paths of a mapping (or of a hierarchy preprocessor). Every member is optional, so an
/// absent <c>with</c> is represented by all members being null. <c>with.type</c> is lifted to <see cref="Mapping.Type"/>.
/// </summary>
/// <param name="Fhir">The FHIR path (FHIRPath with FHIR Connect variables).</param>
/// <param name="OpenEhr">The openEHR path; <c>$reference</c> when the mapping only resolves a reference.</param>
/// <param name="Value">A constant value.</param>
public sealed record WithClause(string? Fhir, string? OpenEhr, string? Value);
