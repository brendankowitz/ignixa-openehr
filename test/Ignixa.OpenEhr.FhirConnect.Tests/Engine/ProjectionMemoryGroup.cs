// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>Runs its tests alone, so a test that measures the memory the process holds is not disturbed by parallel tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProjectionMemoryGroup
{
    public const string Name = "Projection memory, run alone";
}
