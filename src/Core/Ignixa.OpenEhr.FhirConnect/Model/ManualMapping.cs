// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>One item of a mapping's <c>manual</c> list.</summary>
/// <param name="Name">The item name.</param>
/// <param name="Fhir">FHIR paths and constant values to set; empty when absent.</param>
/// <param name="OpenEhr">openEHR paths and constant values to set; empty when absent.</param>
/// <param name="FhirCondition">Applies the item only when this FHIR condition holds.</param>
/// <param name="OpenEhrCondition">Applies the item only when this openEHR condition holds.</param>
/// <param name="Value">A constant value.</param>
/// <param name="Unidirectional">A direction restriction for this item.</param>
/// <param name="Location">The position of the item.</param>
public sealed record ManualMapping(
    string Name,
    IReadOnlyList<ManualEntry> Fhir,
    IReadOnlyList<ManualEntry> OpenEhr,
    MappingCondition? FhirCondition,
    MappingCondition? OpenEhrCondition,
    string? Value,
    MappingDirection? Unidirectional,
    SourceLocation Location)
{
    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<ManualEntry> Fhir { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Fhir);

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<ManualEntry> OpenEhr { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(OpenEhr);
}
