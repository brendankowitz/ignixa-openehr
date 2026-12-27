// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Application.Tests.Sdt.Acceptance;

/// <summary>
/// One step of an aligned canonical path: the RM attribute <paramref name="Attribute"/> of an object of RM type
/// <paramref name="OwnerType"/>, with the item's position for a list. The owning objects on both sides are kept for the
/// divergence predicates; one is <see langword="null"/> where only the other side has the owner.
/// </summary>
public sealed record CanonicalStep(string Attribute, int? Ordinal, string OwnerType, JsonObject? OursOwner, JsonObject? OracleOwner)
{
    public override string ToString() => Ordinal is { } ordinal ? $"{Attribute}[{ordinal}]" : Attribute;
}
