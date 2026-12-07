// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>Snapshots list arguments of the model records, so a record never shares a list with its creator.</summary>
internal static class ModelList
{
    /// <summary>
    /// Returns an immutable copy of <paramref name="items"/> (or the same instance when it already is an
    /// immutable array). The result is an <see cref="ImmutableArray{T}"/> behind <see cref="IReadOnlyList{T}"/>:
    /// casting it to a mutable collection interface gives one whose mutators throw <see cref="NotSupportedException"/>.
    /// </summary>
    public static IReadOnlyList<T> Snapshot<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items is ImmutableArray<T> ? items : ImmutableArray.CreateRange(items);
    }
}
