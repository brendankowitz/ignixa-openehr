// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>A container property's BMM cardinality; <see cref="Upper"/> is null when unbounded.</summary>
internal sealed record BmmCardinality(int Lower, int? Upper);
