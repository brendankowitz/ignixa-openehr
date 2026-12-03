// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>One side of a hierarchy <c>split</c>.</summary>
/// <param name="Create">What to create per occurrence (for example <c>resource</c> or <c>event</c>).</param>
/// <param name="Path">Where to create it; null for the resource or archetype itself.</param>
/// <param name="Unique">Paths whose distinct values start a new element; empty when absent.</param>
public sealed record HierarchySplit(string? Create, string? Path, IReadOnlyList<string> Unique)
{
    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<string> Unique { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Unique);
}
