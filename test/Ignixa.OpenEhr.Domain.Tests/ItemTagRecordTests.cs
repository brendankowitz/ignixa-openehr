// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class ItemTagRecordTests
{
    private static readonly Guid Ehr = Guid.Parse("00000000-0000-4000-8000-0000000000e1");
    private static readonly Guid UidA = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid UidB = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");

    [Fact]
    public void GivenValidValues_WhenConstructed_ThenThePropertiesAreThem()
    {
        var target = new ItemTagTarget(VersionedObjectKind.Composition, UidA);
        var tag = new ItemTag("k", "v", null);

        var record = new ItemTagRecord(Ehr, target, tag);

        record.EhrId.ShouldBe(Ehr);
        record.Target.ShouldBe(target);
        record.Tag.ShouldBe(tag);
    }

    [Fact]
    public void GivenNullArguments_WhenConstructed_ThenItThrowsArgumentNullException()
    {
        var target = new ItemTagTarget(VersionedObjectKind.Composition, UidA);

        Should.Throw<ArgumentNullException>(() => new ItemTagRecord(Ehr, null!, new ItemTag("k", null, null)));
        Should.Throw<ArgumentNullException>(() => new ItemTagRecord(Ehr, target, null!));
    }

    [Fact]
    public void GivenRecordsInAnyOrder_WhenSortedByTheCanonicalOrder_ThenTheyAreByObjectUidThenVersionThenKeyThenTargetPath()
    {
        ItemTagRecord[] expected =
        [
            Record(UidA, null, "a", null),
            Record(UidA, null, "a", "/p"),
            Record(UidA, null, "a", "/q"),
            Record(UidA, null, "b", null),
            Record(UidA, null, "ä", null),
            Record(UidA, 1, "a", null),
            Record(UidA, 2, "a", null),
            Record(UidA, 10, "a", null),
            Record(UidB, null, "a", null),
            Record(UidB, 3, "a", "/p"),
        ];
        ItemTagRecord[] shuffled = [.. expected.OrderByDescending(r => r.Tag.Key, StringComparer.Ordinal).ThenByDescending(r => r.Target.TrunkVersion)];

        ItemTagRecord[] sorted = [.. shuffled.Order(ItemTagRecord.CanonicalOrder)];

        sorted.ShouldBe(expected);
    }

    [Fact]
    public void GivenKeysThatDifferOnlyInCase_WhenSortedByTheCanonicalOrder_ThenTheyCompareOrdinally()
    {
        ItemTagRecord[] sorted = [.. new[] { Record(UidA, null, "a", null), Record(UidA, null, "B", null) }.Order(ItemTagRecord.CanonicalOrder)];

        sorted.Select(r => r.Tag.Key).ShouldBe(["B", "a"]);
    }

    [Fact]
    public void GivenTwoEqualRecords_WhenComparedByTheCanonicalOrder_ThenTheyAreEqual()
    {
        ItemTagRecord.CanonicalOrder.Compare(Record(UidA, 1, "a", "/p"), Record(UidA, 1, "a", "/p")).ShouldBe(0);
    }

    private static ItemTagRecord Record(Guid uid, int? trunk, string key, string? targetPath) =>
        new(
            Ehr,
            new ItemTagTarget(VersionedObjectKind.Composition, uid, trunk is { } v ? $"{uid:D}::sys::{v}" : null),
            new ItemTag(key, null, targetPath));
}
