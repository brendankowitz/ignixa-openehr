// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>The outcome of <see cref="TemporalTextComparer.Compare"/>.</summary>
/// <param name="Difference">The first difference as <c>"$.path: reason"</c>, or null.</param>
/// <param name="Compared">How many temporal values were compared byte for byte.</param>
internal readonly record struct TemporalTextComparison(string? Difference, int Compared);
