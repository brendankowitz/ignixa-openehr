// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Runs its tests alone, so a test that measures process allocations is not disturbed by parallel tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AqlResultLimitGroup
{
    public const string Name = "AQL result limits, run alone";
}
