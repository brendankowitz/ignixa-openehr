// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>One mapping of a model or extension, including nested <c>followedBy</c> and <c>reference</c> mappings.</summary>
/// <param name="Name">The mapping name.</param>
/// <param name="Type">From the mapping <c>type</c> or <c>with.type</c> (both must agree when both are present).</param>
/// <param name="Extension">The extension method; null when absent and for the tolerated nested <c>add</c> marker.</param>
/// <param name="AppendTo">The <c>appendTo</c> target name.</param>
/// <param name="With">The <c>with</c> paths; all members null when <c>with</c> is absent.</param>
/// <param name="Unidirectional">A direction restriction.</param>
/// <param name="Manual">The <c>manual</c> items; empty when absent.</param>
/// <param name="FhirCondition">The <c>fhirCondition</c>.</param>
/// <param name="OpenEhrCondition">The <c>openehrCondition</c>.</param>
/// <param name="FollowedBy">The <c>followedBy.mappings</c>; empty when absent.</param>
/// <param name="Reference">The <c>reference</c>.</param>
/// <param name="SlotArchetype">The model entered at this slot, by name; exclusive with <paramref name="SlotContext"/>.</param>
/// <param name="SlotContext">The sub-context entered at this slot, by name; exclusive with <paramref name="SlotArchetype"/>.</param>
/// <param name="Location">The position of the mapping.</param>
public sealed record Mapping(
    string Name,
    MappingType? Type,
    ExtensionMethod? Extension,
    string? AppendTo,
    WithClause With,
    MappingDirection? Unidirectional,
    IReadOnlyList<ManualMapping> Manual,
    MappingCondition? FhirCondition,
    MappingCondition? OpenEhrCondition,
    IReadOnlyList<Mapping> FollowedBy,
    ReferenceMapping? Reference,
    string? SlotArchetype,
    string? SlotContext,
    SourceLocation Location)
{
    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<ManualMapping> Manual { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Manual);

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<Mapping> FollowedBy { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(FollowedBy);
}
