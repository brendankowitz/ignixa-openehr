// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests;

/// <summary>
/// M1-23 §3: both option records carry the elapsed-time limit (positive, default 30 seconds), its monotonic work clock
/// (default <see cref="TimeProvider.System"/>, distinct from the format's clinical clock) and the operation's token.
/// </summary>
public class DeadlineOptionsTests
{
    public static TheoryData<TimeSpan> NotPositive() => [TimeSpan.Zero, TimeSpan.FromTicks(-1), Timeout.InfiniteTimeSpan, TimeSpan.MinValue];

    [Fact]
    public void GivenNoSettings_WhenTheOptionsAreCreated_ThenTheDeadlineIsThirtySecondsOnTheSystemClockWithNoToken()
    {
        var format = new SdtFormatOptions();
        var web = new WebTemplateOptions();

        (format.MaxElapsedTime, format.WorkClock, format.CancellationToken).ShouldBe((TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None));
        (web.MaxElapsedTime, web.WorkClock, web.CancellationToken).ShouldBe((TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None));
    }

    [Fact]
    public void GivenAFrozenClinicalClock_WhenTheOptionsAreCreated_ThenTheWorkClockIsNotIt()
    {
        var frozen = ScriptedClock.Frozen();

        new SdtFormatOptions { Clock = frozen }.WorkClock.ShouldBe(TimeProvider.System);
    }

    [Theory]
    [MemberData(nameof(NotPositive))]
    public void GivenANonPositiveElapsedTime_WhenSet_ThenItIsRejected(TimeSpan value)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new SdtFormatOptions { MaxElapsedTime = value });
        Should.Throw<ArgumentOutOfRangeException>(() => new WebTemplateOptions { MaxElapsedTime = value });
    }

    [Fact]
    public void GivenTheSmallestPositiveElapsedTime_WhenSet_ThenItIsKept()
    {
        new SdtFormatOptions { MaxElapsedTime = TimeSpan.FromTicks(1) }.MaxElapsedTime.ShouldBe(TimeSpan.FromTicks(1));
        new WebTemplateOptions { MaxElapsedTime = TimeSpan.FromTicks(1) }.MaxElapsedTime.ShouldBe(TimeSpan.FromTicks(1));
    }

    [Fact]
    public void GivenANullWorkClock_WhenSet_ThenItIsRejected()
    {
        Should.Throw<ArgumentNullException>(() => new SdtFormatOptions { WorkClock = null! });
        Should.Throw<ArgumentNullException>(() => new WebTemplateOptions { WorkClock = null! });
    }
}
