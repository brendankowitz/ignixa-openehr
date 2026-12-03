// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql;

/// <summary>
/// A 1-based line and column (UTF-16 code units) in the query text. <see cref="None"/> (0:0) marks a node
/// that was synthesized after parsing, such as an implicit EHR id binding.
/// </summary>
public readonly record struct AqlPosition(int Line, int Column)
{
    public static AqlPosition None => default;

    public override string ToString() => $"{Line}:{Column}";
}
