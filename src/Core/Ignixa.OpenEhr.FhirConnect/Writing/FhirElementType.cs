// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One type the R4 schema allows at a position.</summary>
/// <param name="Code">The wire type code, which names the JSON shape and the choice suffix (<c>Quantity</c>).</param>
/// <param name="Profile">The profile the type is constrained to (<c>http://hl7.org/fhir/StructureDefinition/SimpleQuantity</c>); null for none.</param>
/// <param name="TargetProfiles">
/// For <c>Reference</c>, the canonical URLs of the resource types it may point at; empty when the schema names none.
/// <c>http://hl7.org/fhir/StructureDefinition/Resource</c> allows any resource. Empty for other types.
/// </param>
public sealed record FhirElementType(string Code, string? Profile, IReadOnlyList<string> TargetProfiles);
