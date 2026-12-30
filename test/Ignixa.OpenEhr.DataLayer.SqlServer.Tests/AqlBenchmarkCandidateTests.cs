// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlBenchmarkCandidateTests
{
    [Theory]
    [InlineData("SELECT 1;\nGO\nSELECT 2;\n")]
    [InlineData("SELECT 1;\r\nGO\r\nSELECT 2;\r\n")]
    public void GivenEitherLineEnding_WhenSplittingASetup_ThenGoSeparatesTheBatches(string setup) =>
        new AqlBenchmarkCandidate("a", string.Empty, setup).SetupBatches.ShouldBe(["SELECT 1;", "SELECT 2;\n"]);

    [Fact]
    public void GivenASetupBesideAnotherCandidate_WhenTiming_ThenItIsRefused()
    {
        AqlBenchmarkCandidate plain = new("plain", string.Empty, null);
        AqlBenchmarkCandidate changed = new("changed", string.Empty, "SELECT 1;");

        Should.Throw<InvalidOperationException>(() => AqlBenchmarkCandidate.RequireComparableTimings([plain, changed]))
            .Message.ShouldContain("'changed'");
        Should.NotThrow(() => AqlBenchmarkCandidate.RequireComparableTimings([changed]));
        Should.NotThrow(() => AqlBenchmarkCandidate.RequireComparableTimings([plain, plain]));
    }
}
