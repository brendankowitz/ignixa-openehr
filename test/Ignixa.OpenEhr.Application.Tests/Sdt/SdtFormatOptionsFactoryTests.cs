// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// <see cref="SdtFormatOptionsFactory"/> gives every read and write of one attempt the same captured clock and the
/// operator's terminology rows, keeps the Sdt default limits for one payload, and shares the attempt's aggregate budget
/// between the payloads of a contribution.
/// </summary>
public sealed class SdtFormatOptionsFactoryTests
{
    private static readonly DateTimeOffset Captured = new(2026, 12, 19, 1, 2, 3, 456, TimeSpan.Zero);

    [Fact]
    public void GivenACapturedInstant_WhenOptionsAreCreated_ThenTheClockIsFixedAtThatInstant()
    {
        SdtFormatOptions options = Factory().Create(Captured);

        options.Clock.GetUtcNow().ShouldBe(Captured);
        options.Clock.GetUtcNow().ShouldBe(Captured);
        options.Clock.GetUtcNow().Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void GivenAnInstantWithAnOffset_WhenOptionsAreCreated_ThenTheClockReadsItInUtc()
    {
        var local = new DateTimeOffset(2026, 12, 19, 14, 2, 3, TimeSpan.FromHours(13));

        SdtFormatOptions options = Factory().Create(local);

        options.Clock.GetUtcNow().ShouldBe(new DateTimeOffset(2026, 12, 19, 1, 2, 3, TimeSpan.Zero));
        options.Clock.GetUtcNow().Offset.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void GivenTwoCreations_WhenTheirClocksAreRead_ThenEachKeepsItsOwnInstant()
    {
        SdtFormatOptionsFactory factory = Factory();

        SdtFormatOptions first = factory.Create(Captured);
        SdtFormatOptions second = factory.Create(Captured.AddHours(1));

        first.Clock.GetUtcNow().ShouldBe(Captured);
        second.Clock.GetUtcNow().ShouldBe(Captured.AddHours(1));
    }

    [Fact]
    public void GivenTheOperatorsRows_WhenOptionsAreCreated_ThenTheyCarryTheSnapshotRows()
    {
        var rows = new SdtOptions();
        rows.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = "setting", Language = "en", Code = "238", Display = "other care" });
        var settings = new SdtSettings(rows);

        SdtFormatOptions options = new SdtFormatOptionsFactory(settings, TimeProvider.System).Create(Captured);

        options.TerminologyRows.ShouldBe(settings.TerminologyRows);
        options.TerminologyRows.ShouldBe([new SdtTerminologyRow("setting", "en", "238", "other care")]);
    }

    [Fact]
    public void GivenNoRows_WhenOptionsAreCreated_ThenThereAreNoTerminologyRows()
    {
        Factory().Create(Captured).TerminologyRows.ShouldBeEmpty();
    }

    [Fact]
    public void GivenOnePayload_WhenOptionsAreCreated_ThenEveryLimitIsTheSdtDefault()
    {
        SdtFormatOptions options = Factory().Create(Captured);

        AssertDefaultLimits(options);
        options.MaxWorkUnits.ShouldBe(4_000_000);
        options.MaxNodes.ShouldBe(200_000);
        options.MaxTextCharacters.ShouldBe(32L * 1024 * 1024);
        options.MaxOutputBytes.ShouldBe(64 * 1024 * 1024);
    }

    [Fact]
    public void GivenTwoPayloads_WhenOptionsAreCreated_ThenEachKeepsTheDefaultBecauseTheAggregateIsTwiceIt()
    {
        SdtFormatOptions options = Factory().Create(Captured, payloadCount: 2);

        (options.MaxWorkUnits, options.MaxNodes, options.MaxTextCharacters).ShouldBe((4_000_000, 200_000, 32L * 1024 * 1024));
        AssertDefaultLimits(options);
    }

    [Fact]
    public void GivenTwoPayloads_WhenOptionsAreCreated_ThenEachGetsHalfTheAggregateOutput()
    {
        SdtFormatOptions options = Factory().Create(Captured, payloadCount: 2);

        options.MaxOutputBytes.ShouldBe(32 * 1024 * 1024);
    }

    [Fact]
    public void GivenThreePayloads_WhenOptionsAreCreated_ThenEachGetsAThirdOfTheAggregateRoundedDown()
    {
        SdtFormatOptions options = Factory().Create(Captured, payloadCount: 3);

        options.MaxWorkUnits.ShouldBe(2_666_666);
        options.MaxNodes.ShouldBe(133_333);
        options.MaxTextCharacters.ShouldBe(22_369_621L);
        options.MaxOutputBytes.ShouldBe(22_369_621);
        AssertDefaultLimits(options);
    }

    [Fact]
    public void GivenFiveHundredPayloads_WhenOptionsAreCreated_ThenEachGetsAFiveHundredthOfTheAggregate()
    {
        SdtFormatOptions options = Factory().Create(Captured, payloadCount: 500);

        options.MaxWorkUnits.ShouldBe(16_000);
        options.MaxNodes.ShouldBe(800);
        options.MaxTextCharacters.ShouldBe(134_217L);
        options.MaxOutputBytes.ShouldBe(134_217);
    }

    [Fact]
    public void GivenTheMostPayloads_WhenOptionsAreCreated_ThenEachGetsAtLeastOneNode()
    {
        SdtFormatOptions options = Factory().Create(Captured, payloadCount: SdtFormatOptionsFactory.MaxPayloads);

        options.MaxWorkUnits.ShouldBe(20);
        options.MaxNodes.ShouldBe(1);
        options.MaxTextCharacters.ShouldBe(167L);
        options.MaxOutputBytes.ShouldBe(167);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(400_001)]
    [InlineData(int.MaxValue)]
    public void GivenAPayloadCountOutsideOneToTheMost_WhenOptionsAreCreated_ThenItIsAProgrammerError(int payloadCount)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Factory().Create(Captured, payloadCount));
    }

    [Fact]
    public void GivenNoSettings_WhenTheFactoryIsConstructed_ThenItIsAProgrammerError()
    {
        Should.Throw<ArgumentNullException>(() => new SdtFormatOptionsFactory(null!, TimeProvider.System));
    }

    [Fact]
    public async Task GivenOneFactory_WhenOptionsAreCreatedConcurrently_ThenEachSeesItsOwnClock()
    {
        SdtFormatOptionsFactory factory = Factory();

        DateTimeOffset[] read = await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() =>
            factory.Create(Captured.AddMinutes(i), (i % 5) + 1).Clock.GetUtcNow())));

        read.ShouldBe(Enumerable.Range(0, 64).Select(i => Captured.AddMinutes(i)));
    }

    private static SdtFormatOptionsFactory Factory() => new(new SdtSettings(new SdtOptions()), TimeProvider.System);

    // Everything but the four aggregate-shared limits is the Sdt default.
    private static void AssertDefaultLimits(SdtFormatOptions options)
    {
        var defaults = new SdtFormatOptions();
        (options.MaxInputBytes, options.MaxKeys, options.MaxKeyLength, options.MaxSegments, options.MaxSuffixes, options.MaxIndex)
            .ShouldBe((defaults.MaxInputBytes, defaults.MaxKeys, defaults.MaxKeyLength, defaults.MaxSegments, defaults.MaxSuffixes, defaults.MaxIndex));
        (options.MaxArrayLength, options.MaxDepth, options.MaxValueBytes, options.MaxIssues)
            .ShouldBe((defaults.MaxArrayLength, defaults.MaxDepth, defaults.MaxValueBytes, defaults.MaxIssues));
    }
}
