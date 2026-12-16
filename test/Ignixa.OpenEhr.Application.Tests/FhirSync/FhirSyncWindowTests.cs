// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirSync;

namespace Ignixa.OpenEhr.Application.Tests.FhirSync;

public sealed class FhirSyncWindowTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 4, 5, 6, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(Now);

    [Fact]
    public void GivenNoCheckpoint_WhenPlanning_ThenTheWindowRunsFromTheInitialStartToNowMinusTheSkew()
    {
        FhirSyncWindow window = FhirSyncWindow.Plan(Tenant(), checkpoint: null, _time);

        window.ShouldBe(new FhirSyncWindow(FhirSyncTestSettings.InitialStart, new DateTimeOffset(2026, 12, 15, 4, 4, 36, TimeSpan.Zero)));
        window.IsEmpty.ShouldBeFalse();
    }

    [Fact]
    public void GivenACheckpoint_WhenPlanning_ThenTheWindowStartsTheOverlapBeforeIt()
    {
        FhirSyncWindow window = FhirSyncWindow.Plan(Tenant(), new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero), _time);

        window.Start.ShouldBe(new DateTimeOffset(2026, 12, 15, 3, 55, 0, TimeSpan.Zero));
        window.End.ShouldBe(new DateTimeOffset(2026, 12, 15, 4, 4, 36, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void GivenAStartNotBeforeTheEnd_WhenPlanning_ThenTheWindowIsEmpty(int secondsPastTheEnd)
    {
        FhirSyncTenantOptions options = FhirSyncTestSettings.ValidTenant();
        options.Overlap = TimeSpan.Zero;
        FhirSyncTenant tenant = FhirSyncTestSettings.Settings(null, options).Tenants.ShouldHaveSingleItem();

        FhirSyncWindow window = FhirSyncWindow.Plan(tenant, Now - tenant.Skew + TimeSpan.FromSeconds(secondsPastTheEnd), _time);

        window.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void GivenAWindow_WhenBuildingTheFirstPageUri_ThenItIsTheSystemHistoryOfTheBaseWithEncodedUtcInstantsAndThePageSize()
    {
        FhirSyncTenantOptions options = FhirSyncTestSettings.ValidTenant();
        options.PageSize = 25;
        FhirSyncTenant tenant = FhirSyncTestSettings.Settings(null, options).Tenants.ShouldHaveSingleItem();
        var window = new FhirSyncWindow(
            new DateTimeOffset(2026, 12, 15, 6, 0, 0, 123, TimeSpan.FromHours(2)),
            new DateTimeOffset(2026, 12, 15, 4, 4, 36, TimeSpan.Zero));

        Uri uri = window.FirstPageUri(tenant);

        uri.AbsoluteUri.ShouldBe(
            "https://fhir.example.org/r4/_history?_since=2026-12-15T04%3A00%3A00.1230000%2B00%3A00&_until=2026-12-15T04%3A04%3A36.0000000%2B00%3A00&_count=25");
        tenant.IsUnderSourceBase(uri).ShouldBeTrue();
    }

    [Fact]
    public void GivenAWindow_WhenAskingWhetherItHoldsAnInstant_ThenItsStartIsInAndItsEndIsOut()
    {
        var start = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, 3, 1, 11, 0, 0, TimeSpan.Zero);
        var window = new FhirSyncWindow(start, end);

        window.Contains(start).ShouldBeTrue();
        window.Contains(new DateTimeOffset(2026, 3, 1, 11, 0, 0, TimeSpan.FromHours(1))).ShouldBeTrue();
        window.Contains(end.AddTicks(-1)).ShouldBeTrue();
        window.Contains(end).ShouldBeFalse();
        window.Contains(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.FromHours(1))).ShouldBeFalse();
        window.Contains(start.AddTicks(-1)).ShouldBeFalse();
    }

    [Fact]
    public void GivenACheckpointLessThanTheOverlapAfterTheEarliestInstant_WhenPlanning_ThenTheWindowStartsAtTheEarliestInstant()
    {
        FhirSyncWindow window = FhirSyncWindow.Plan(Tenant(), DateTimeOffset.MinValue.AddMinutes(1), _time);

        window.Start.ShouldBe(DateTimeOffset.MinValue);
        window.End.ShouldBe(new DateTimeOffset(2026, 12, 15, 4, 4, 36, TimeSpan.Zero));
    }

    [Fact]
    public void GivenACheckpointWhoseLocalTimeIsWithinTheOverlapOfTheEarliest_WhenPlanning_ThenTheStartIsTheOverlapBeforeItInUtc()
    {
        var checkpoint = new DateTimeOffset(DateTime.MinValue.AddMinutes(1), TimeSpan.FromHours(-14));

        FhirSyncWindow window = FhirSyncWindow.Plan(Tenant(), checkpoint, _time);

        window.Start.ShouldBe(new DateTimeOffset(DateTime.MinValue.AddHours(14).AddMinutes(-4), TimeSpan.Zero));
    }

    [Fact]
    public void GivenAClockLessThanTheSkewAfterTheEarliestInstant_WhenPlanning_ThenTheWindowEndsAtTheEarliestInstantAndIsEmpty()
    {
        var early = new ManualTimeProvider(DateTimeOffset.MinValue.AddSeconds(10));

        FhirSyncWindow window = FhirSyncWindow.Plan(Tenant(), checkpoint: null, early);

        window.End.ShouldBe(DateTimeOffset.MinValue);
        window.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void GivenAWindowAndACheckpointAfterItsStart_WhenShrinking_ThenItsStartStaysAndItsSpanAfterTheCheckpointIsHalved()
    {
        var checkpoint = new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero);
        var window = new FhirSyncWindow(checkpoint.AddMinutes(-5), checkpoint.AddMinutes(10));

        window.TryShrink(checkpoint, out FhirSyncWindow? shrunk).ShouldBeTrue();

        shrunk.ShouldBe(new FhirSyncWindow(checkpoint.AddMinutes(-5), checkpoint.AddMinutes(5)));
    }

    [Theory]
    [InlineData(6, 5)]
    [InlineData(9, 5)]
    [InlineData(12, 6)]
    public void GivenASpanAfterTheFloorOfMoreThanTheMinimum_WhenShrinking_ThenTheShrunkSpanIsHalfOfItButNotLessThanTheMinimum(int seconds, int shrunkSeconds)
    {
        var floor = new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero);

        new FhirSyncWindow(floor, floor.AddSeconds(seconds)).TryShrink(floor, out FhirSyncWindow? shrunk).ShouldBeTrue();

        shrunk.ShouldNotBeNull().End.ShouldBe(floor.AddSeconds(shrunkSeconds));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(1)]
    [InlineData(-60)]
    public void GivenASpanAfterTheFloorOfTheMinimumOrLess_WhenShrinking_ThenItCannotShrink(int seconds)
    {
        var floor = new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero);

        new FhirSyncWindow(floor.AddMinutes(-5), floor.AddSeconds(seconds)).TryShrink(floor, out FhirSyncWindow? shrunk).ShouldBeFalse();

        shrunk.ShouldBeNull();
        FhirSyncWindow.MinimumSpan.ShouldBe(TimeSpan.FromSeconds(5));
    }

    private static FhirSyncTenant Tenant() =>
        FhirSyncTestSettings.Settings(null, FhirSyncTestSettings.ValidTenant()).Tenants.ShouldHaveSingleItem();
}
