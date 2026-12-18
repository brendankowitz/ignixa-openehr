// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class PurgeResultTests
{
    private static readonly PurgeTombstone Tombstone = new(
        new TenantId(1),
        PurgeTarget.Ehr(Guid.NewGuid()),
        new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero),
        new PurgeAudit("admin-1", PurgeReason.GdprErasure),
        []);

    private static readonly PurgeCounts Counts = new(1, 1, 1, 0, 0, 0, 0, 0, 0, 0);

    [Fact]
    public void GivenTheHierarchy_WhenItsSubtypesAreListed_ThenOnlyTheNestedOutcomesDeriveFromIt()
    {
        Type[] derived = [.. typeof(PurgeResult).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(PurgeResult)))];

        derived.Select(type => type.Name).Order(StringComparer.Ordinal).ShouldBe(
            ["AlreadyPurged", "CompositionNotFound", "EhrNotFound", "LimitExceeded", "PendingReceipt", "Purged"]);
        derived.ShouldAllBe(type => type.IsSealed && type.DeclaringType == typeof(PurgeResult));
    }

    [Fact]
    public void GivenATombstoneAndCounts_WhenOutcomesAreBuilt_ThenTheyCarryThem()
    {
        new PurgeResult.Purged(Tombstone, Counts).Tombstone.ShouldBe(Tombstone);
        new PurgeResult.Purged(Tombstone, Counts).Counts.ShouldBe(Counts);
        new PurgeResult.AlreadyPurged(Tombstone).Tombstone.ShouldBe(Tombstone);
        new PurgeResult.LimitExceeded(Counts).Counts.ShouldBe(Counts);
    }

    [Fact]
    public void GivenNullParts_WhenOutcomesAreBuilt_ThenTheyThrow()
    {
        Should.Throw<ArgumentNullException>(() => new PurgeResult.Purged(null!, Counts));
        Should.Throw<ArgumentNullException>(() => new PurgeResult.Purged(Tombstone, null!));
        Should.Throw<ArgumentNullException>(() => new PurgeResult.AlreadyPurged(null!));
        Should.Throw<ArgumentNullException>(() => new PurgeResult.LimitExceeded(null!));
    }
}
