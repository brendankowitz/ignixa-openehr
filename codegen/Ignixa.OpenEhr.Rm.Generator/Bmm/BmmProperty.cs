// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

internal sealed record BmmProperty(
    string Name,
    string? Documentation,
    BmmType Type,
    bool IsMandatory,
    BmmCardinality? Cardinality);
