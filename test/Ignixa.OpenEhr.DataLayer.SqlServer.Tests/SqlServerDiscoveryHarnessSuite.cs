// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Stand-in for a SQL Server subclass of a portable contract suite: a concrete class that inherits the plain
/// <c>[Fact]</c> and <c>[Theory]</c> methods of <see cref="OpenEhrStoreContractTestBase"/>. It is internal, so real
/// discovery never runs it (xUnit discovers public classes only); <see cref="SqlServerTestFrameworkDiscovererTests"/>
/// discovers it by name, because xUnit does not discover abstract classes.
/// </summary>
#pragma warning disable xUnit1000 // Test classes must be public: this one must not be run.
internal sealed class SqlServerDiscoveryHarnessSuite : OpenEhrStoreContractTestBase
#pragma warning restore xUnit1000
{
    public const string OwnSkipReason = "skipped by its own attribute";

    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() =>
        throw new InvalidOperationException("The discovery harness is only discovered, never run.");

    [Fact]
    public Task GivenInheritedFact_WhenRun_ThenItNeverRuns() => Task.CompletedTask;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task GivenInheritedTheory_WhenRun_ThenItNeverRuns(int row)
    {
        row.ShouldBeGreaterThan(0);
        return Task.CompletedTask;
    }

    [Fact(Skip = OwnSkipReason)]
    public Task GivenFactSkippedByItself_WhenRun_ThenItNeverRuns() => Task.CompletedTask;
}
