// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The <c>spec</c> header.</summary>
/// <param name="System">The mapped standard (<c>FHIR</c>).</param>
/// <param name="FhirVersion">The FHIR release (<c>spec.version</c>, <c>R4</c>).</param>
/// <param name="Extends">For an extension, the <c>metadata.name</c> of the model it extends.</param>
/// <param name="Unidirectional">A direction restriction for the whole file.</param>
/// <param name="OpenEhrArchetype"><c>openEhrConfig.archetype</c>.</param>
/// <param name="OpenEhrRevision"><c>openEhrConfig.revision</c>, recorded but not checked.</param>
/// <param name="FhirStructureDefinition"><c>fhirConfig.structureDefinition</c>.</param>
public sealed record MappingSpec(
    string System,
    string FhirVersion,
    string? Extends,
    MappingDirection? Unidirectional,
    string? OpenEhrArchetype,
    string? OpenEhrRevision,
    string? FhirStructureDefinition);
