// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class ItemTagResultTests
{
    [Fact]
    public void GivenAList_WhenTagListIsBuiltFromIt_ThenLaterChangesToTheListAndCastsDoNotReachTheResult()
    {
        var record = new ItemTagRecord(
            Guid.NewGuid(), new ItemTagTarget(VersionedObjectKind.Composition, Guid.NewGuid()), new ItemTag("k", null, null));
        List<ItemTagRecord> source = [record];

        var result = new ItemTagResult.TagList(source);
        source.Clear();

        result.Records.ShouldBe([record]);
        Should.Throw<NotSupportedException>(() => ((IList<ItemTagRecord>)result.Records).Add(record));
    }

    [Fact]
    public void GivenNullRecords_WhenTagListIsBuilt_ThenItThrowsArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => new ItemTagResult.TagList(null!));
    }
}
