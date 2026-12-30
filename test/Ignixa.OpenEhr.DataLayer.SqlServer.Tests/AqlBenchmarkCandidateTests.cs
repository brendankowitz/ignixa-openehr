// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class AqlBenchmarkCandidateTests
{
    [Theory]
    [InlineData("SELECT 1;\nGO\nSELECT 2;")]
    [InlineData("SELECT 1;\r\nGO\r\nSELECT 2;")]
    [InlineData("GO\nSELECT 1;\nGO\nSELECT 2;")]
    [InlineData("SELECT 1;\nGO\nSELECT 2;\nGO")]
    [InlineData("SELECT 1;\nGO\nGO\nSELECT 2;")]
    [InlineData("SELECT 1;\n go \nSELECT 2;")]
    public void GivenGoOnALineOfItsOwn_WhenSplittingASetup_ThenItSeparatesTheBatches(string setup) =>
        new AqlBenchmarkCandidate("a", string.Empty, setup).SetupBatches.ShouldBe(["SELECT 1;", "SELECT 2;"]);

    [Fact]
    public void GivenGoInsideALongerLine_WhenSplittingASetup_ThenItStaysInTheBatch() =>
        new AqlBenchmarkCandidate("a", string.Empty, "SELECT 'GO';\n-- GO on").SetupBatches.ShouldBe(["SELECT 'GO';\n-- GO on"]);

    [Fact]
    public void GivenNoSetup_WhenSplittingIt_ThenThereIsNoBatch() =>
        new AqlBenchmarkCandidate("a", string.Empty, null).SetupBatches.ShouldBeEmpty();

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
