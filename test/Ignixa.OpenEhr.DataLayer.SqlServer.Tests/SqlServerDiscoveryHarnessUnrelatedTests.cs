// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A test class that is not a contract suite: discovery must leave it alone when SQL Server is not configured. Internal
/// so real discovery never runs it; the discovery tests discover it by name.
/// </summary>
#pragma warning disable xUnit1000 // Test classes must be public: this one must not be run.
internal sealed class SqlServerDiscoveryHarnessUnrelatedTests
#pragma warning restore xUnit1000
{
    [Fact]
    public Task GivenUnrelatedFact_WhenRun_ThenItNeverRuns() => Task.CompletedTask;
}
