// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>The cardinality of a container attribute (AOM <c>CARDINALITY</c>).</summary>
/// <param name="IsOrdered">Whether the container is ordered.</param>
/// <param name="IsUnique">Whether members must be unique.</param>
/// <param name="Interval">The allowed number of members.</param>
public sealed record Cardinality(bool IsOrdered, bool IsUnique, Interval<int> Interval);
