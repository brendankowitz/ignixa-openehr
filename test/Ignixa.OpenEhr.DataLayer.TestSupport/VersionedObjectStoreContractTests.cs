// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Contract of <see cref="IVersionedObjectStore"/> reads: lookups by uid, version and time, history, copies.</summary>
public abstract class VersionedObjectStoreContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenCommittedComposition_WhenVersionedObjectIsRead_ThenItHasKindEhrAndCreationTime()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid, minutes: 4);

        VersionedObjectRecord? record = await stores.VersionedObjects.GetVersionedObjectAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None);

        record.ShouldBe(new VersionedObjectRecord(compositionUid, ehr.EhrId, VersionedObjectKind.Composition, TestRm.At(4)));
        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, ehr.StatusUid, CancellationToken.None))!
            .Kind.ShouldBe(VersionedObjectKind.EhrStatus);
    }

    [Fact]
    public async Task GivenUnknownVersionedObject_WhenRead_ThenEveryLookupFindsNothing()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var unknownUid = Guid.NewGuid();

        (await stores.VersionedObjects.GetVersionedObjectAsync(Tenant1, ehr.EhrId, unknownUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetLatestVersionAsync(Tenant1, ehr.EhrId, unknownUid, CancellationToken.None)).ShouldBeNull();
        (await stores.VersionedObjects.GetVersionAsync(Tenant1, ehr.EhrId, TestRm.VersionId(unknownUid, 1), CancellationToken.None))
            .ShouldBeNull();
        (await stores.VersionedObjects.GetVersionAtTimeAsync(Tenant1, ehr.EhrId, unknownUid, TestRm.At(100), CancellationToken.None))
            .ShouldBeNull();
        (await stores.VersionedObjects.GetVersionsAsync(Tenant1, ehr.EhrId, unknownUid, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenVersionChain_WhenGetVersionIsCalled_ThenOnlyTheExactUidMatches()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2), "second"));

        VersionRecord? first = await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, TestRm.VersionId(compositionUid, 1), CancellationToken.None);
        VersionRecord? wrongSystem = await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, TestRm.VersionId(compositionUid, 1, "another-system"), CancellationToken.None);
        VersionRecord? missingVersion = await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, TestRm.VersionId(compositionUid, 3), CancellationToken.None);

        first.ShouldNotBeNull().Version.ShouldBe(1);
        first.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("Test composition");
        wrongSystem.ShouldBeNull();
        missingVersion.ShouldBeNull();
    }

    [Fact]
    public async Task GivenVersion_WhenGetVersionIsCalledWithTheSystemIdInAnotherCase_ThenNothingIsFound()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

        VersionRecord? otherCase = await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, TestRm.VersionId(compositionUid, 1, TestRm.SystemId.ToUpperInvariant()), CancellationToken.None);

        otherCase.ShouldBeNull();
    }

    [Fact]
    public async Task GivenVersionChain_WhenGetVersionAtTimeIsCalled_ThenTheLatestVersionCommittedNotAfterTheTimeIsReturned()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid, minutes: 10);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(20)));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 3, TestRm.At(30)));

        (await AtAsync(stores, ehr.EhrId, compositionUid, 9)).ShouldBeNull();
        (await AtAsync(stores, ehr.EhrId, compositionUid, 10))!.Version.ShouldBe(1);
        (await AtAsync(stores, ehr.EhrId, compositionUid, 19))!.Version.ShouldBe(1);
        (await AtAsync(stores, ehr.EhrId, compositionUid, 20))!.Version.ShouldBe(2);
        (await AtAsync(stores, ehr.EhrId, compositionUid, 29))!.Version.ShouldBe(2);
        (await AtAsync(stores, ehr.EhrId, compositionUid, 1000))!.Version.ShouldBe(3);
    }

    [Fact]
    public async Task GivenVersionsCommittedOneMillisecondApart_WhenGetVersionAtTimeIsCalledAtEachInstant_ThenThatVersionIsReturned()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();

        // Millisecond instants a store keeping less than millisecond precision would round together or apart
        // (SQL Server datetime, for one, stores .123, .124 and .125 as .123, .123 and .127).
        DateTimeOffset first = TestRm.At(10).AddMilliseconds(123);
        DateTimeOffset second = first.AddMilliseconds(1);
        DateTimeOffset third = first.AddMilliseconds(2);
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, first));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, second));
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 3, third));

        (await AtAsync(stores, ehr.EhrId, compositionUid, first.AddMilliseconds(-1))).ShouldBeNull();
        (await AtAsync(stores, ehr.EhrId, compositionUid, first)).ShouldNotBeNull().ShouldSatisfyAllConditions(
            v => v.Version.ShouldBe(1), v => v.TimeCommitted.ShouldBe(first));
        (await AtAsync(stores, ehr.EhrId, compositionUid, second)).ShouldNotBeNull().ShouldSatisfyAllConditions(
            v => v.Version.ShouldBe(2), v => v.TimeCommitted.ShouldBe(second));
        (await AtAsync(stores, ehr.EhrId, compositionUid, third)).ShouldNotBeNull().ShouldSatisfyAllConditions(
            v => v.Version.ShouldBe(3), v => v.TimeCommitted.ShouldBe(third));
    }

    [Fact]
    public async Task GivenTwoVersionsCommittedAtTheSameTime_WhenGetVersionAtTimeIsCalled_ThenTheHigherVersionIsReturned()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid, minutes: 10);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(10)));

        (await AtAsync(stores, ehr.EhrId, compositionUid, 9)).ShouldBeNull();
        (await AtAsync(stores, ehr.EhrId, compositionUid, 10))!.Version.ShouldBe(2);
        (await AtAsync(stores, ehr.EhrId, compositionUid, 11))!.Version.ShouldBe(2);
    }

    [Fact]
    public async Task GivenVersionChain_WhenVersionsAreListed_ThenTheyAreOrderedByVersionAscending()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        await CommitAsync(stores, Tenant1, TestWrites.UpdateComposition(ehr.EhrId, compositionUid, 2, TestRm.At(2)));
        await CommitAsync(stores, Tenant1, TestWrites.DeleteComposition(ehr.EhrId, compositionUid, 3, TestRm.At(3)));

        IReadOnlyList<VersionRecord> versions = await stores.VersionedObjects.GetVersionsAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None);

        versions.Select(v => v.Version).ShouldBe([1, 2, 3]);
        versions.Select(v => v.Uid.Value).ShouldBe(
            [VersionText(compositionUid, 1), VersionText(compositionUid, 2), VersionText(compositionUid, 3)]);
        versions.Select(v => v.PrecedingVersionUid?.Value).ShouldBe(
            [null, VersionText(compositionUid, 1), VersionText(compositionUid, 2)]);
        versions.Select(v => v.IsDeleted).ShouldBe([false, false, true]);
    }

    [Fact]
    public async Task GivenCommittedComposition_WhenRead_ThenTheStoredContentRoundTrips()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        VersionWrite version = TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1), "round trip");
        await CommitAsync(stores, Tenant1, TestWrites.Contribution(ehr.EhrId, TestRm.At(1), [version]));

        VersionRecord stored = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();

        OpenEhrJson.Serialize(stored.Data!).ShouldBe(OpenEhrJson.Serialize(version.Data!));
        OpenEhrJson.Serialize(stored.CommitAudit).ShouldBe(OpenEhrJson.Serialize(version.CommitAudit));
    }

    [Fact]
    public async Task GivenReadVersion_WhenTheCallerMutatesIt_ThenTheStoredVersionIsUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CommitAsync(stores, Tenant1, TestWrites.CreateComposition(ehr.EhrId, compositionUid, TestRm.At(1), "original"));
        VersionRecord first = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();

        first.Data.ShouldBeOfType<Composition>().Name!.Value = "mutated";
        first.CommitAudit.SystemId = "mutated";

        VersionRecord second = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        second.ShouldNotBeSameAs(first);
        second.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("original");
        second.CommitAudit.SystemId.ShouldBe(TestRm.SystemId);
    }

    [Fact]
    public async Task GivenCommittedWrite_WhenTheCallerMutatesTheWrittenObject_ThenTheStoredVersionIsUnchanged()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        VersionWrite version = TestWrites.CreateCompositionVersion(compositionUid, TestRm.At(1), "original");
        await CommitAsync(stores, Tenant1, TestWrites.Contribution(ehr.EhrId, TestRm.At(1), [version]));

        version.Data.ShouldBeOfType<Composition>().Name!.Value = "mutated after commit";
        version.CommitAudit.SystemId = "mutated after commit";

        VersionRecord stored = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        stored.Data.ShouldBeOfType<Composition>().Name!.Value.ShouldBe("original");
        stored.CommitAudit.SystemId.ShouldBe(TestRm.SystemId);
    }

    [Fact]
    public async Task GivenWriteWhoseReadUidsAreMutatedBeforeCommit_WhenCommitted_ThenTheValidatedUidsAreStored()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        VersionWrite update = TestWrites.UpdateCompositionVersion(compositionUid, 2, TestRm.At(2));

        update.Uid.Value = $"{Guid.NewGuid():D}::{TestRm.SystemId}::1";
        update.ExpectedPrecedingVersionUid!.Value = $"{Guid.NewGuid():D}::{TestRm.SystemId}::9";
        await CommitAsync(stores, Tenant1, TestWrites.Contribution(ehr.EhrId, TestRm.At(2), [update]));

        VersionRecord stored = (await stores.VersionedObjects.GetLatestVersionAsync(
            Tenant1, ehr.EhrId, compositionUid, CancellationToken.None)).ShouldNotBeNull();
        stored.Uid.Value.ShouldBe(VersionText(compositionUid, 2));
        stored.PrecedingVersionUid!.Value.ShouldBe(VersionText(compositionUid, 1));
    }

    // {uid} stands for the object id the selector names, so a selector is malformed only in the way its case names.
    public static TheoryData<string?> MalformedSelectors { get; } = new()
    {
        null,
        string.Empty,
        "not an OBJECT_VERSION_ID",
        "{uid}::test-system",
        "{uid}::test-system::1::1",
        "{uid}::test-system::0",
        "{uid}::test-system::01",
        "{uid}::test-system::1.1",
        "{uid}::test system::1",
        "::test-system::1",
    };

    [Theory]
    [MemberData(nameof(MalformedSelectors))]
    public async Task GivenSelectorThatIsNotAValidObjectVersionId_WhenGetVersionIsCalled_ThenThrowsArgumentException(string? value)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        ObjectVersionId selector = Selector(value, compositionUid);

        await Should.ThrowAsync<ArgumentException>(
            () => stores.VersionedObjects.GetVersionAsync(Tenant1, ehr.EhrId, selector, CancellationToken.None));
    }

    // The selector is validated before anything is looked up, so the EHR having no such object is no reason to answer null.
    [Theory]
    [MemberData(nameof(MalformedSelectors))]
    public async Task GivenSelectorThatIsNotAValidObjectVersionIdAndNoSuchObjectInTheEhr_WhenGetVersionIsCalled_ThenThrowsArgumentException(
        string? value)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        ObjectVersionId selector = Selector(value, Guid.NewGuid());

        await Should.ThrowAsync<ArgumentException>(
            () => stores.VersionedObjects.GetVersionAsync(Tenant1, ehr.EhrId, selector, CancellationToken.None));
    }

    // The tenant has data, but not this EHR.
    [Theory]
    [MemberData(nameof(MalformedSelectors))]
    public async Task GivenSelectorThatIsNotAValidObjectVersionIdAndNoSuchEhr_WhenGetVersionIsCalled_ThenThrowsArgumentException(string? value)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        _ = await CreateEhrAsync(stores, Tenant1);
        ObjectVersionId selector = Selector(value, Guid.NewGuid());

        await Should.ThrowAsync<ArgumentException>(
            () => stores.VersionedObjects.GetVersionAsync(Tenant1, Guid.NewGuid(), selector, CancellationToken.None));
    }

    // The tenant has no data at all.
    [Theory]
    [MemberData(nameof(MalformedSelectors))]
    public async Task GivenSelectorThatIsNotAValidObjectVersionIdAndATenantWithoutData_WhenGetVersionIsCalled_ThenThrowsArgumentException(
        string? value)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        ObjectVersionId selector = Selector(value, Guid.NewGuid());

        await Should.ThrowAsync<ArgumentException>(
            () => stores.VersionedObjects.GetVersionAsync(Tenant1, Guid.NewGuid(), selector, CancellationToken.None));
    }

    private static ObjectVersionId Selector(string? value, Guid objectId) =>
        new() { Value = value?.Replace("{uid}", objectId.ToString("D"), StringComparison.Ordinal) };

    // Each is a valid OBJECT_VERSION_ID, but no stored version can have it: stored object ids are lower-case D-form UUIDs
    // and only trunk versions are stored.
    [Theory]
    [InlineData("1.2.840.113619.2::test-system::1")]
    [InlineData("composition.example::test-system::1")]
    [InlineData("{uid-n}::test-system::1")]
    [InlineData("{uid-upper}::test-system::1")]
    [InlineData("{uid}::test-system::1.1.1")]
    [InlineData("{uid}::test-system::1.2.1")]
    public async Task GivenValidSelectorWithANonCanonicalObjectIdOrABranchVersion_WhenGetVersionIsCalled_ThenNull(string value)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        string text = value
            .Replace("{uid-n}", compositionUid.ToString("N"), StringComparison.Ordinal)
            .Replace("{uid-upper}", compositionUid.ToString("D").ToUpperInvariant(), StringComparison.Ordinal)
            .Replace("{uid}", compositionUid.ToString("D"), StringComparison.Ordinal);

        VersionRecord? found = await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, ObjectVersionId.Parse(text), CancellationToken.None);

        found.ShouldBeNull();
        (await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, TestRm.VersionId(compositionUid, 1), CancellationToken.None)).ShouldNotBeNull();
    }

    // Guid.TryParseExact(D) takes a 0x/0X prefix inside a group, so these selectors parse to the stored object's UUID
    // although they are not its canonical text. (OBJECT_VERSION_ID already refuses a "+" sign, so none can reach the store.)
    [Theory]
    [InlineData("0xabcdef-0034-4234-9234-123456789012")]
    [InlineData("0XABCDEF-0034-4234-9234-123456789012")]
    [InlineData("00abcdef-0x34-4234-9234-123456789012")]
    public async Task GivenSelectorWhoseObjectIdIsAHexPrefixedSpellingOfAStoredObjectId_WhenGetVersionIsCalled_ThenNull(string objectId)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.Parse("00abcdef-0034-4234-9234-123456789012");
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);

        VersionRecord? found = await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, ObjectVersionId.Create(objectId, TestRm.SystemId, 1), CancellationToken.None);

        found.ShouldBeNull();
        Guid.TryParseExact(objectId, "D", out Guid parsed).ShouldBeTrue();
        parsed.ShouldBe(compositionUid);
        (await stores.VersionedObjects.GetVersionAsync(
            Tenant1, ehr.EhrId, TestRm.VersionId(compositionUid, 1), CancellationToken.None)).ShouldNotBeNull();
    }

    private Task<VersionRecord?> AtAsync(OpenEhrStoreSet stores, Guid ehrId, Guid uid, int minutes) =>
        AtAsync(stores, ehrId, uid, TestRm.At(minutes));

    private Task<VersionRecord?> AtAsync(OpenEhrStoreSet stores, Guid ehrId, Guid uid, DateTimeOffset time) =>
        stores.VersionedObjects.GetVersionAtTimeAsync(Tenant1, ehrId, uid, time, CancellationToken.None);
}
