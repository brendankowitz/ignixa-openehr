// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the optional <see cref="IItemTagStore"/> port, which a store implements alongside
/// <see cref="Ignixa.OpenEhr.Domain.Storage.IVersionedObjectStore"/>. A DataLayer subscribes (subclasses this suite) once
/// its store implements the port, and every test then fails if it does not. A DataLayer whose store lacks the port does
/// not subclass it, so it runs none of these tests rather than passing them vacuously: this repository uses xUnit 2,
/// which has no runtime skip (<c>Assert.Skip</c> is xUnit 3), and an early return would be reported as a pass. A store
/// without the port answers 501 for every item tag operation.
/// </summary>
public abstract class ItemTagStoreContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenTagsOnAComposition_WhenListed_ThenTheyAreReturnedInCanonicalOrderWithTheirTargetAndOwner()
    {
        Scene scene = await CreateSceneAsync();
        ItemTag[] tags = [Tag("b"), Tag("a", "1", "/q"), Tag("a"), Tag("a", null, "/p"), Tag("B")];

        ItemTagResult replaced = await scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.Composition, tags, CancellationToken.None);
        ItemTagResult listed = await scene.Tags.ListAsync(Tenant1, scene.EhrId, scene.Composition, CancellationToken.None);

        ItemTagRecord[] expected =
        [
            .. new[] { Tag("B"), Tag("a"), Tag("a", null, "/p"), Tag("a", "1", "/q"), Tag("b") }
                .Select(tag => new ItemTagRecord(scene.EhrId, scene.Composition, tag)),
        ];
        Records(replaced).ShouldBe(expected);
        Records(listed).ShouldBe(expected);
    }

    [Fact]
    public async Task GivenNoTags_WhenListed_ThenTheListIsEmptyForEveryKindOfTarget()
    {
        Scene scene = await CreateSceneAsync();

        foreach (ItemTagTarget target in (ItemTagTarget[])[scene.Composition, scene.CompositionVersion(1), scene.Status, scene.StatusVersion(1)])
        {
            Records(await scene.Tags.ListAsync(Tenant1, scene.EhrId, target, CancellationToken.None)).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task GivenTagsOnAVersionedObjectAndOnOneOfItsVersions_WhenListed_ThenTheListsAreIndependent()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("container"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("version"), Tag("version-too", "x"));

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("container")]);
        (await TagsOfAsync(scene, scene.CompositionVersion(1))).ShouldBe([Tag("version"), Tag("version-too", "x")]);
        (await TagsOfAsync(scene, scene.Status)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenExistingTags_WhenReplaced_ThenTheNewListReplacesThemAndIsNotMerged()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("old"), Tag("kept", "before"));

        ItemTagResult replaced = await ReplaceAsync(scene, scene.Composition, Tag("kept", "after"), Tag("new"));

        Records(replaced).Select(r => r.Tag).ShouldBe([Tag("kept", "after"), Tag("new")]);
        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("kept", "after"), Tag("new")]);
    }

    [Fact]
    public async Task GivenExistingTags_WhenReplacedByAnEmptyList_ThenTheTargetHasNoTagsAndTheOthersKeepTheirs()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("a"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("b"));

        Records(await ReplaceAsync(scene, scene.Composition)).ShouldBeEmpty();

        (await TagsOfAsync(scene, scene.Composition)).ShouldBeEmpty();
        (await TagsOfAsync(scene, scene.CompositionVersion(1))).ShouldBe([Tag("b")]);
        Records(await scene.Tags.ListByEhrAsync(Tenant1, scene.EhrId, NoFilter, CancellationToken.None)).Select(r => r.Tag).ShouldBe([Tag("b")]);
    }

    [Fact]
    public async Task GivenTagsOnAnEhrStatusAndItsVersion_WhenReplacedAndListed_ThenTheyAreStoredOnThatTarget()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Status, Tag("status", "container"));
        await ReplaceAsync(scene, scene.StatusVersion(1), Tag("status", "version", "/subject"));

        (await TagsOfAsync(scene, scene.Status)).ShouldBe([Tag("status", "container")]);
        (await TagsOfAsync(scene, scene.StatusVersion(1))).ShouldBe([Tag("status", "version", "/subject")]);
        (await TagsOfAsync(scene, scene.Composition)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTagsWithOneKeyAtSeveralTargetPaths_WhenDeletedByThatKey_ThenEveryOneOfThemIsRemovedFromThatTargetOnly()
    {
        Scene scene = await CreateSceneAsync();
        Guid otherUid = Guid.NewGuid();
        await CreateCompositionAsync(scene.StoreSet, Tenant1, scene.EhrId, otherUid, minutes: 2);
        var other = new ItemTagTarget(VersionedObjectKind.Composition, otherUid);
        await ReplaceAsync(scene, scene.Composition, Tag("risk"), Tag("risk", null, "/a"), Tag("risk", "v", "/b"), Tag("other"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("risk"));
        await ReplaceAsync(scene, other, Tag("risk"));

        ItemTagResult deleted = await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.Composition, "risk", CancellationToken.None);

        Records(deleted).Select(r => r.Tag).ShouldBe([Tag("risk"), Tag("risk", null, "/a"), Tag("risk", "v", "/b")]);
        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("other")]);
        (await TagsOfAsync(scene, scene.CompositionVersion(1))).ShouldBe([Tag("risk")]);
        Records(await scene.Tags.ListAsync(Tenant1, scene.EhrId, other, CancellationToken.None)).Select(r => r.Tag).ShouldBe([Tag("risk")]);
    }

    [Fact]
    public async Task GivenATargetWithoutTheKey_WhenDeleted_ThenKeyNotFoundAndNothingChanges()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("risk"));

        // Keys compare ordinally: a different case or a longer key is not the key.
        foreach (string key in (string[])["Risk", "risk ", "ris", "absent"])
        {
            (await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.Composition, key, CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.KeyNotFound>();
        }

        (await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.CompositionVersion(1), "risk", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.KeyNotFound>();
        (await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.Composition, "risk", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();
        (await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.Composition, "risk", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.KeyNotFound>();
    }

    [Fact]
    public async Task GivenATargetThatDoesNotExistInTheEhr_WhenUsed_ThenEveryOperationIsTargetNotFoundAndNothingIsStored()
    {
        Scene scene = await CreateSceneAsync();
        EhrIds otherEhr = await CreateEhrAsync(scene.StoreSet, Tenant1);
        Guid otherCompositionUid = Guid.NewGuid();
        await CreateCompositionAsync(scene.StoreSet, Tenant1, otherEhr.EhrId, otherCompositionUid);
        Guid unknown = Guid.NewGuid();
        ItemTagTarget[] missing =
        [
            new(VersionedObjectKind.Composition, unknown),
            new(VersionedObjectKind.Composition, unknown, OpenEhrTestRm.VersionId(unknown, 1).Value),
            new(VersionedObjectKind.Composition, otherCompositionUid),
            new(VersionedObjectKind.Composition, otherCompositionUid, OpenEhrTestRm.VersionId(otherCompositionUid, 1).Value),
            new(VersionedObjectKind.EhrStatus, otherEhr.StatusUid),
            new(VersionedObjectKind.EhrStatus, scene.CompositionUid),
            new(VersionedObjectKind.Composition, scene.StatusUid),
            new(VersionedObjectKind.EhrStatus, scene.CompositionUid, OpenEhrTestRm.VersionId(scene.CompositionUid, 1).Value),
            new(VersionedObjectKind.Composition, scene.StatusUid, OpenEhrTestRm.VersionId(scene.StatusUid, 1).Value),
            scene.CompositionVersion(2),
            new(VersionedObjectKind.Composition, scene.CompositionUid, OpenEhrTestRm.VersionId(scene.CompositionUid, 1, "another-system").Value),
            new(VersionedObjectKind.EhrStatus, scene.StatusUid, OpenEhrTestRm.VersionId(scene.StatusUid, 2).Value),
        ];

        foreach (ItemTagTarget target in missing)
        {
            string label = $"{target.Kind} {target.VersionedObjectUid} {target.VersionUid}";
            (await scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, target, [Tag("k")], CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TargetNotFound>(label);
            (await scene.Tags.ListAsync(Tenant1, scene.EhrId, target, CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TargetNotFound>(label);
            (await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, target, "k", CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TargetNotFound>(label);
        }

        Records(await scene.Tags.ListByEhrAsync(Tenant1, scene.EhrId, NoFilter, CancellationToken.None)).ShouldBeEmpty();
        Records(await scene.Tags.ListByEhrAsync(Tenant1, otherEhr.EhrId, NoFilter, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEhrThatDoesNotExist_WhenUsed_ThenEveryOperationIsEhrNotFound()
    {
        Scene scene = await CreateSceneAsync();
        Guid unknownEhr = Guid.NewGuid();

        (await scene.Tags.ReplaceAsync(Tenant1, unknownEhr, scene.Composition, [Tag("k")], CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.ListAsync(Tenant1, unknownEhr, scene.Composition, CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.DeleteAsync(Tenant1, unknownEhr, scene.Composition, "k", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.ListByEhrAsync(Tenant1, unknownEhr, NoFilter, CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.ListAsync(Tenant1, unknownEhr, new ItemTagTarget(VersionedObjectKind.Composition, Guid.NewGuid()), CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
    }

    [Fact]
    public async Task GivenTagsOnSeveralTargets_WhenListedByEhr_ThenEveryTagOfTheEhrIsReturnedInCanonicalOrder()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("c", "1"), Tag("a", "1"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("b", "2", "/p"));
        await ReplaceAsync(scene, scene.Status, Tag("s"));
        await ReplaceAsync(scene, scene.StatusVersion(1), Tag("t", null, "/subject"));
        EhrIds otherEhr = await CreateEhrAsync(scene.StoreSet, Tenant1);
        await scene.Tags.ReplaceAsync(
            Tenant1, otherEhr.EhrId, new ItemTagTarget(VersionedObjectKind.EhrStatus, otherEhr.StatusUid), [Tag("not-ours")], CancellationToken.None);

        ItemTagResult listed = await scene.Tags.ListByEhrAsync(Tenant1, scene.EhrId, NoFilter, CancellationToken.None);

        // The targets come in the order of their uids; within one target the container's tags precede its versions'.
        IEnumerable<ItemTagRecord> composition =
        [
            Rec(scene, scene.Composition, Tag("a", "1")),
            Rec(scene, scene.Composition, Tag("c", "1")),
            Rec(scene, scene.CompositionVersion(1), Tag("b", "2", "/p")),
        ];
        IEnumerable<ItemTagRecord> status =
        [
            Rec(scene, scene.Status, Tag("s")),
            Rec(scene, scene.StatusVersion(1), Tag("t", null, "/subject")),
        ];
        ItemTagRecord[] expected = string.CompareOrdinal(scene.CompositionUid.ToString("D"), scene.StatusUid.ToString("D")) < 0
            ? [.. composition, .. status]
            : [.. status, .. composition];
        Records(listed).ShouldBe(expected);
    }

    [Fact]
    public async Task GivenTagsOnSeveralVersionsOfOneObject_WhenListedByEhr_ThenTheContainerComesFirstThenTheVersionsInNumericOrder()
    {
        Scene scene = await CreateSceneAsync();
        for (int trunk = 2; trunk <= 10; trunk++)
        {
            await CommitAsync(
                scene.StoreSet,
                Tenant1,
                OpenEhrTestWrites.UpdateComposition(scene.EhrId, scene.CompositionUid, trunk, OpenEhrTestRm.At(trunk)));
        }

        // One key everywhere and set in reverse, so only the target decides the order; "10" sorts before "2" as text.
        await ReplaceAsync(scene, scene.CompositionVersion(10), Tag("k", "v10"));
        await ReplaceAsync(scene, scene.CompositionVersion(2), Tag("k", "v2"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("k", "v1"));
        await ReplaceAsync(scene, scene.Composition, Tag("k", "container"));

        IReadOnlyList<ItemTagRecord> listed = await ByEhrAsync(scene);

        listed.Select(r => r.Tag.Value).ShouldBe(["container", "v1", "v2", "v10"]);
        listed.Select(r => r.Target.TrunkVersion).ShouldBe([null, 1, 2, 10]);
    }

    [Fact]
    public async Task GivenFilters_WhenListedByEhr_ThenEachSelectsByExactTextAndTheyCombine()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("risk", "high", "/a"), Tag("risk", "low"), Tag("note"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("risk", "high"), Tag("path", "x", "/a"));
        await ReplaceAsync(scene, scene.Status, Tag("risk", "high", "/a"), Tag("Risk", "High"));

        (await ByEhrAsync(scene, key: "risk")).Count.ShouldBe(4);
        (await ByEhrAsync(scene, value: "high")).Count.ShouldBe(3);
        (await ByEhrAsync(scene, targetPath: "/a")).Count.ShouldBe(3);
        (await ByEhrAsync(scene, key: "risk", value: "high")).Count.ShouldBe(3);
        (await ByEhrAsync(scene, key: "risk", targetPath: "/a")).Count.ShouldBe(2);
        (await ByEhrAsync(scene, value: "x", targetPath: "/a")).Select(r => r.Tag).ShouldBe([Tag("path", "x", "/a")]);
        (await ByEhrAsync(scene, key: "risk", value: "high", targetPath: "/a")).Select(r => r.Target.VersionUid is null).ShouldBe([true, true]);

        // Exact: another case, a prefix and a tag with no value or path do not match.
        (await ByEhrAsync(scene, key: "RISK")).ShouldBeEmpty();
        (await ByEhrAsync(scene, key: "ris")).ShouldBeEmpty();
        (await ByEhrAsync(scene, value: "hig")).ShouldBeEmpty();
        (await ByEhrAsync(scene, targetPath: "/")).ShouldBeEmpty();
        (await ByEhrAsync(scene, key: "note", value: "x")).ShouldBeEmpty();
        (await ByEhrAsync(scene, key: "absent")).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEhrWithoutTags_WhenListedByEhr_ThenTheListIsEmpty()
    {
        Scene scene = await CreateSceneAsync();

        Records(await scene.Tags.ListByEhrAsync(Tenant1, scene.EhrId, NoFilter, CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTagsOnVersionOneAndTheContainer_WhenANewVersionIsCommitted_ThenTheTagsStayWhereTheyWere()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("container"));
        await ReplaceAsync(scene, scene.CompositionVersion(1), Tag("one"));
        await CommitAsync(
            scene.StoreSet,
            Tenant1,
            OpenEhrTestWrites.UpdateComposition(scene.EhrId, scene.CompositionUid, 2, OpenEhrTestRm.At(2)));

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("container")]);
        (await TagsOfAsync(scene, scene.CompositionVersion(1))).ShouldBe([Tag("one")]);
        (await TagsOfAsync(scene, scene.CompositionVersion(2))).ShouldBeEmpty();

        await ReplaceAsync(scene, scene.CompositionVersion(2), Tag("two"));
        (await TagsOfAsync(scene, scene.CompositionVersion(1))).ShouldBe([Tag("one")]);
        (await TagsOfAsync(scene, scene.CompositionVersion(2))).ShouldBe([Tag("two")]);
    }

    [Fact]
    public async Task GivenALogicallyDeletedComposition_WhenItsTagsAreUsed_ThenTheyCanStillBeReplacedListedAndDeleted()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("before"));
        await CommitAsync(
            scene.StoreSet, Tenant1, OpenEhrTestWrites.DeleteComposition(scene.EhrId, scene.CompositionUid, 2, OpenEhrTestRm.At(2)));

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("before")]);
        await ReplaceAsync(scene, scene.Composition, Tag("before"), Tag("after"));
        await ReplaceAsync(scene, scene.CompositionVersion(2), Tag("deletion"));

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("after"), Tag("before")]);
        (await TagsOfAsync(scene, scene.CompositionVersion(2))).ShouldBe([Tag("deletion")]);
        (await scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.Composition, "after", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.TagList>();
        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("before")]);
    }

    [Fact]
    public async Task GivenTwoTagsWithTheSameKeyAndTargetPath_WhenReplaced_ThenItThrowsArgumentExceptionAndNothingChanges()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("kept"));

        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.Composition, [Tag("k", "1", "/p"), Tag("k", "2", "/p")], CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.Composition, [Tag("k"), Tag("k", "v")], CancellationToken.None));

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("kept")]);
    }

    [Fact]
    public async Task GivenTagsThatDifferInKeyOrTargetPathOrCase_WhenReplaced_ThenTheyAreDistinctAndAllStored()
    {
        Scene scene = await CreateSceneAsync();

        await ReplaceAsync(scene, scene.Composition, Tag("k"), Tag("k", null, "/p"), Tag("k", null, "/P"), Tag("K"), Tag("kk"));

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("K"), Tag("k"), Tag("k", null, "/P"), Tag("k", null, "/p"), Tag("kk")]);
    }

    [Fact]
    public async Task GivenMoreThanTheMaximumNumberOfTags_WhenReplaced_ThenItThrowsArgumentExceptionAndNothingChanges()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("kept"));
        ItemTag[] atTheLimit = [.. Enumerable.Range(0, IItemTagStore.MaxTagsPerTarget).Select(i => Tag($"key-{i:D3}"))];

        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ReplaceAsync(
                Tenant1, scene.EhrId, scene.Composition, [.. atTheLimit, Tag("one-too-many")], CancellationToken.None));
        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("kept")]);

        Records(await scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.Composition, atTheLimit, CancellationToken.None)).Count.ShouldBe(100);
        (await TagsOfAsync(scene, scene.Composition)).ShouldBe(atTheLimit);
    }

    [Fact]
    public async Task GivenInvalidArgumentsToReplaceOnAMissingTarget_WhenReplaced_ThenTheProgrammerErrorIsReportedBeforeTheTargetIsLooked()
    {
        Scene scene = await CreateSceneAsync();
        var missing = new ItemTagTarget(VersionedObjectKind.Composition, Guid.NewGuid());

        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, missing, [Tag("k"), Tag("k")], CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ReplaceAsync(Tenant1, Guid.NewGuid(), missing, [Tag("k"), Tag("k")], CancellationToken.None));
    }

    [Fact]
    public async Task GivenTextWithNonAsciiCharactersAndPunctuation_WhenStoredAndListed_ThenItIsReturnedCharacterForCharacter()
    {
        Scene scene = await CreateSceneAsync();
        ItemTag[] tags =
        [
            new("naïve ключ 標籤", "Ünïcödé — ✓", "/content[at0001, 'naïve']"),
            new("\U0001F600 pair", "\U0001F680\U0001F600", "/\U0001F680"),
            new("a;b,c\"d=e", "x;y,\"z\"=1; q=\"r,s\"", null),
            new("spaces inside", "  padded  ", null),
            new("with \u2028 line separator", "\u00A0nbsp\u00A0", null),
        ];

        await scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.CompositionVersion(1), tags, CancellationToken.None);

        (await TagsOfAsync(scene, scene.CompositionVersion(1))).ToHashSet().SetEquals(tags).ShouldBeTrue();
        foreach (ItemTag tag in tags)
        {
            ItemTagRecord found = (await ByEhrAsync(scene, key: tag.Key, value: tag.Value, targetPath: tag.TargetPath)).ShouldHaveSingleItem();
            found.Tag.ShouldBe(tag);
        }
    }

    [Fact]
    public async Task GivenTheLongestTexts_WhenStoredAndListed_ThenTheyAreReturnedUnchanged()
    {
        Scene scene = await CreateSceneAsync();
        var tag = new ItemTag(new string('k', ItemTag.MaxKeyLength), new string('v', ItemTag.MaxValueLength), new string('p', ItemTag.MaxTargetPathLength));

        await ReplaceAsync(scene, scene.Composition, tag);

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([tag]);
    }

    [Fact]
    public async Task GivenTagsOfOneTenant_WhenAnotherTenantUsesTheSameIds_ThenItSeesNothingAndChangesNothing()
    {
        Scene scene = await CreateSceneAsync();
        await ReplaceAsync(scene, scene.Composition, Tag("mine"));

        (await scene.Tags.ListAsync(Tenant2, scene.EhrId, scene.Composition, CancellationToken.None)).ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.ReplaceAsync(Tenant2, scene.EhrId, scene.Composition, [Tag("theirs")], CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.DeleteAsync(Tenant2, scene.EhrId, scene.Composition, "mine", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.ListByEhrAsync(Tenant2, scene.EhrId, NoFilter, CancellationToken.None)).ShouldBeOfType<ItemTagResult.EhrNotFound>();

        (await TagsOfAsync(scene, scene.Composition)).ShouldBe([Tag("mine")]);
    }

    [Fact]
    public async Task GivenAnEhrOfAnotherTenant_WhenTheTargetIsTheTenantsOwn_ThenTheTenantSeesItsOwnDataOnly()
    {
        Scene scene = await CreateSceneAsync();
        EhrIds theirs = await CreateEhrAsync(scene.StoreSet, Tenant2);
        var theirStatus = new ItemTagTarget(VersionedObjectKind.EhrStatus, theirs.StatusUid);
        await scene.Tags.ReplaceAsync(Tenant2, theirs.EhrId, theirStatus, [Tag("theirs")], CancellationToken.None);

        (await scene.Tags.ListAsync(Tenant1, theirs.EhrId, theirStatus, CancellationToken.None)).ShouldBeOfType<ItemTagResult.EhrNotFound>();
        (await scene.Tags.ListAsync(Tenant1, scene.EhrId, theirStatus, CancellationToken.None)).ShouldBeOfType<ItemTagResult.TargetNotFound>();
        Records(await scene.Tags.ListByEhrAsync(Tenant1, scene.EhrId, NoFilter, CancellationToken.None)).ShouldBeEmpty();
        Records(await scene.Tags.ListAsync(Tenant2, theirs.EhrId, theirStatus, CancellationToken.None)).Select(r => r.Tag).ShouldBe([Tag("theirs")]);
    }

    [Fact]
    public async Task GivenTagsInBothTenants_WhenEachUsesTheOthersIds_ThenNothingIsReadReplacedOrDeletedAcrossTheBoundaryInEitherDirection()
    {
        Scene mine = await CreateSceneAsync();
        EhrIds theirEhr = await CreateEhrAsync(mine.StoreSet, Tenant2);
        var theirCompositionUid = Guid.NewGuid();
        await CreateCompositionAsync(mine.StoreSet, Tenant2, theirEhr.EhrId, theirCompositionUid);
        var theirs = new Scene(mine.StoreSet, mine.Tags, Tenant2, theirEhr.EhrId, theirEhr.StatusUid, theirCompositionUid);
        await ReplaceAsync(mine, mine.Composition, Tag("mine"), Tag("shared-key", "mine-value"));
        await ReplaceAsync(theirs, theirs.Composition, Tag("theirs"), Tag("shared-key", "their-value"));

        foreach ((Scene owner, Scene intruder) in new[] { (mine, theirs), (theirs, mine) })
        {
            // The intruder's tenant with the owner's EHR and target: the EHR is not there.
            (await owner.Tags.ListAsync(intruder.Tenant, owner.EhrId, owner.Composition, CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.EhrNotFound>();
            (await owner.Tags.ReplaceAsync(intruder.Tenant, owner.EhrId, owner.Composition, [Tag("planted")], CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.EhrNotFound>();
            (await owner.Tags.DeleteAsync(intruder.Tenant, owner.EhrId, owner.Composition, "shared-key", CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.EhrNotFound>();
            (await owner.Tags.ListByEhrAsync(intruder.Tenant, owner.EhrId, NoFilter, CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.EhrNotFound>();

            // The intruder's own EHR with the owner's target: the target is not there.
            (await owner.Tags.ListAsync(intruder.Tenant, intruder.EhrId, owner.Composition, CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TargetNotFound>();
            (await owner.Tags.ReplaceAsync(intruder.Tenant, intruder.EhrId, owner.Composition, [Tag("planted")], CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TargetNotFound>();
            (await owner.Tags.DeleteAsync(intruder.Tenant, intruder.EhrId, owner.Composition, "shared-key", CancellationToken.None))
                .ShouldBeOfType<ItemTagResult.TargetNotFound>();
        }

        (await TagsOfAsync(mine, mine.Composition)).ShouldBe([Tag("mine"), Tag("shared-key", "mine-value")]);
        (await TagsOfAsync(theirs, theirs.Composition)).ShouldBe([Tag("shared-key", "their-value"), Tag("theirs")]);
        (await ByEhrAsync(mine)).Select(r => r.Tag.Key).ShouldBe(["mine", "shared-key"]);
        (await ByEhrAsync(theirs)).Select(r => r.Tag.Key).ShouldBe(["shared-key", "theirs"]);
    }

    [Fact]
    public async Task GivenTheSameEhrIdAndObjectUidInBothTenants_WhenEachUsesTheirTags_ThenEachSeesAndChangesOnlyItsOwn()
    {
        // Ids are unique per tenant, not across tenants, so two tenants may hold the very same EHR and composition uids.
        OpenEhrStoreSet stores = await CreateStoresAsync();
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull("The store does not implement IItemTagStore.");
        var ehrId = Guid.NewGuid();
        var compositionUid = Guid.NewGuid();
        var scenes = new List<Scene>();
        foreach (TenantId tenant in (TenantId[])[Tenant1, Tenant2])
        {
            EhrIds ehr = await CreateEhrAsync(stores, tenant, ehrId: ehrId);
            await CreateCompositionAsync(stores, tenant, ehrId, compositionUid);
            scenes.Add(new Scene(stores, tags, tenant, ehrId, ehr.StatusUid, compositionUid));
        }

        Scene one = scenes[0];
        Scene two = scenes[1];
        await ReplaceAsync(one, one.Composition, Tag("one"), Tag("shared", "from-one"));
        await ReplaceAsync(two, two.Composition, Tag("two"), Tag("shared", "from-two"), Tag("two-more"));
        await ReplaceAsync(one, one.CompositionVersion(1), Tag("one-version"));

        // Each sees only its own, by every read.
        (await TagsOfAsync(one, one.Composition)).ShouldBe([Tag("one"), Tag("shared", "from-one")]);
        (await TagsOfAsync(two, two.Composition)).ShouldBe([Tag("shared", "from-two"), Tag("two"), Tag("two-more")]);
        (await ByEhrAsync(one)).Select(r => r.Tag.Key).ShouldBe(["one", "shared", "one-version"]);
        (await ByEhrAsync(two)).Select(r => r.Tag.Key).ShouldBe(["shared", "two", "two-more"]);
        (await ByEhrAsync(one, key: "shared")).Select(r => r.Tag.Value).ShouldBe(["from-one"]);
        (await TagsOfAsync(two, two.CompositionVersion(1))).ShouldBeEmpty();

        // A replace by one leaves the other's list as it was, and a delete removes only the caller's tags.
        await ReplaceAsync(one, one.Composition, Tag("one-replaced"));
        (await TagsOfAsync(two, two.Composition)).ShouldBe([Tag("shared", "from-two"), Tag("two"), Tag("two-more")]);

        Records(await tags.DeleteAsync(Tenant2, ehrId, two.Composition, "shared", CancellationToken.None))
            .Select(r => r.Tag.Value).ShouldBe(["from-two"]);
        (await tags.DeleteAsync(Tenant2, ehrId, two.Composition, "one-replaced", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.KeyNotFound>();
        (await TagsOfAsync(one, one.Composition)).ShouldBe([Tag("one-replaced")]);
        (await TagsOfAsync(two, two.Composition)).ShouldBe([Tag("two"), Tag("two-more")]);

        Records(await tags.DeleteAsync(Tenant1, ehrId, one.Composition, "one-replaced", CancellationToken.None)).Count.ShouldBe(1);
        (await tags.DeleteAsync(Tenant1, ehrId, one.Composition, "two", CancellationToken.None)).ShouldBeOfType<ItemTagResult.KeyNotFound>();
        (await TagsOfAsync(one, one.Composition)).ShouldBeEmpty();
        (await TagsOfAsync(two, two.Composition)).ShouldBe([Tag("two"), Tag("two-more")]);
        (await ByEhrAsync(one)).Select(r => r.Tag.Key).ShouldBe(["one-version"]);
        (await ByEhrAsync(two)).Select(r => r.Tag.Key).ShouldBe(["two", "two-more"]);

        // Clearing one tenant's list leaves the other's.
        await ReplaceAsync(two, two.Composition);
        (await ByEhrAsync(two)).ShouldBeEmpty();
        (await ByEhrAsync(one)).Select(r => r.Tag.Key).ShouldBe(["one-version"]);
    }

    [Fact]
    public async Task GivenTheDefaultTenantId_WhenAnyMethodIsCalled_ThenItThrowsArgumentException()
    {
        Scene scene = await CreateSceneAsync();
        TenantId none = default;

        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ReplaceAsync(none, scene.EhrId, scene.Composition, [Tag("k")], CancellationToken.None), "ReplaceAsync");
        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ListAsync(none, scene.EhrId, scene.Composition, CancellationToken.None), "ListAsync");
        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.DeleteAsync(none, scene.EhrId, scene.Composition, "k", CancellationToken.None), "DeleteAsync");
        await Should.ThrowAsync<ArgumentException>(
            () => scene.Tags.ListByEhrAsync(none, scene.EhrId, NoFilter, CancellationToken.None), "ListByEhrAsync");
    }

    [Fact]
    public async Task GivenNullArguments_WhenAnyMethodIsCalled_ThenItThrowsArgumentNullException()
    {
        Scene scene = await CreateSceneAsync();

        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, null!, [Tag("k")], CancellationToken.None), "ReplaceAsync target");
        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.Composition, null!, CancellationToken.None), "ReplaceAsync tags");
        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.ReplaceAsync(Tenant1, scene.EhrId, scene.Composition, [null!], CancellationToken.None), "ReplaceAsync tag");
        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.ListAsync(Tenant1, scene.EhrId, null!, CancellationToken.None), "ListAsync target");
        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.DeleteAsync(Tenant1, scene.EhrId, null!, "k", CancellationToken.None), "DeleteAsync target");
        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.DeleteAsync(Tenant1, scene.EhrId, scene.Composition, null!, CancellationToken.None), "DeleteAsync key");
        await Should.ThrowAsync<ArgumentNullException>(
            () => scene.Tags.ListByEhrAsync(Tenant1, scene.EhrId, null!, CancellationToken.None), "ListByEhrAsync filter");
    }

    private static readonly ItemTagFilter NoFilter = new(null, null, null);

    private static ItemTag Tag(string key, string? value = null, string? targetPath = null) => new(key, value, targetPath);

    private static ItemTagRecord Rec(Scene scene, ItemTagTarget target, ItemTag tag) => new(scene.EhrId, target, tag);

    private static IReadOnlyList<ItemTagRecord> Records(ItemTagResult result) => result.ShouldBeOfType<ItemTagResult.TagList>().Records;

    private static Task<ItemTagResult> ReplaceAsync(Scene scene, ItemTagTarget target, params ItemTag[] tags) =>
        scene.Tags.ReplaceAsync(scene.Tenant, scene.EhrId, target, tags, CancellationToken.None);

    private static async Task<IReadOnlyList<ItemTag>> TagsOfAsync(Scene scene, ItemTagTarget target) =>
        [.. Records(await scene.Tags.ListAsync(scene.Tenant, scene.EhrId, target, CancellationToken.None)).Select(r => r.Tag)];

    private static async Task<IReadOnlyList<ItemTagRecord>> ByEhrAsync(
        Scene scene, string? key = null, string? value = null, string? targetPath = null) =>
        Records(await scene.Tags.ListByEhrAsync(scene.Tenant, scene.EhrId, new ItemTagFilter(key, value, targetPath), CancellationToken.None));

    private async Task<Scene> CreateSceneAsync()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull("The store does not implement IItemTagStore.");
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var compositionUid = Guid.NewGuid();
        await CreateCompositionAsync(stores, Tenant1, ehr.EhrId, compositionUid);
        return new Scene(stores, tags, Tenant1, ehr.EhrId, ehr.StatusUid, compositionUid);
    }

    /// <summary>An EHR with its EHR_STATUS and one composition, all at version 1, in tenant 1.</summary>
    private sealed record Scene(OpenEhrStoreSet StoreSet, IItemTagStore Tags, TenantId Tenant, Guid EhrId, Guid StatusUid, Guid CompositionUid)
    {
        public ItemTagTarget Composition => new(VersionedObjectKind.Composition, CompositionUid);

        public ItemTagTarget Status => new(VersionedObjectKind.EhrStatus, StatusUid);

        public ItemTagTarget CompositionVersion(int trunk) =>
            new(VersionedObjectKind.Composition, CompositionUid, OpenEhrTestRm.VersionId(CompositionUid, trunk).Value);

        public ItemTagTarget StatusVersion(int trunk) =>
            new(VersionedObjectKind.EhrStatus, StatusUid, OpenEhrTestRm.VersionId(StatusUid, trunk).Value);
    }
}
