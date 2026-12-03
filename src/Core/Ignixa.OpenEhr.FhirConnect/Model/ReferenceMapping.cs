// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>A mapping's <c>reference</c>: mappings applied to the referenced resource of <paramref name="ResourceType"/>.</summary>
public sealed record ReferenceMapping(string ResourceType, IReadOnlyList<Mapping> Mappings)
{
    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<Mapping> Mappings { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Mappings);
}
