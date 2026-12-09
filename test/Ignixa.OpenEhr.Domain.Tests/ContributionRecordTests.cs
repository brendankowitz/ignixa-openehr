// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class ContributionRecordTests
{
    private static readonly ContributionVersionRef First = new(
        ObjectVersionId.Create("11111111-1111-1111-1111-111111111111", "sys", 1), VersionedObjectKind.Composition);

    private static readonly ContributionVersionRef Other = new(
        ObjectVersionId.Create("22222222-2222-2222-2222-222222222222", "sys", 1), VersionedObjectKind.Composition);

    [Fact]
    public void GivenTheVersionsArrayChangedAfterConstruction_WhenReadingVersions_ThenTheRecordIsUnaffected()
    {
        ContributionVersionRef[] versions = [First];
        ContributionRecord record = Record(versions);

        versions[0] = Other;

        record.Versions.ShouldBe([First]);
    }

    [Fact]
    public void GivenARecordBuiltFromAnArray_WhenItsVersionsAreCastToAMutableListAndChanged_ThenTheChangeIsRejectedAndTheRecordIsUnaffected()
    {
        ContributionVersionRef[] versions = [First];
        ContributionRecord record = Record(versions);
        var exposed = (IList<ContributionVersionRef>)record.Versions;

        Should.Throw<NotSupportedException>(() => exposed[0] = Other);

        record.Versions.ShouldBe([First]);
        record.Versions.ShouldNotBeAssignableTo<ContributionVersionRef[]>();
    }

    [Fact]
    public void GivenARecord_WhenItsVersionsAreReachedThroughTheNonGenericSyncRoot_ThenNoMutableStorageIsExposed()
    {
        ContributionRecord record = Record([First]);
        var collection = (ICollection)record.Versions;

        Should.Throw<NotSupportedException>(() => collection.SyncRoot);

        record.Versions.ShouldBe([First]);
    }

    private static ContributionRecord Record(IReadOnlyList<ContributionVersionRef> versions) =>
        new(Guid.NewGuid(), Guid.NewGuid(), new AuditDetails(), versions, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
}
