// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Tags;

public sealed class ItemTagHandlerTests : ItemTagTestBase
{
    private const VersionedObjectKind Composition = VersionedObjectKind.Composition;
    private const VersionedObjectKind Status = VersionedObjectKind.EhrStatus;

    [Fact]
    public async Task GivenTagsSetOnAComposition_WhenGotByItsUid_ThenTheStoredListIsReturnedInCanonicalOrder()
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(
            f.EhrId, Composition, f.Composition, In("b", "2"), In("a", "1", "/content[at0001]"), In("a"));
        OpenEhrResult<IReadOnlyList<ItemTagView>> got = await GetAsync(f.EhrId, Composition, f.Composition);

        ItemTagView[] expected = [f.CompositionView("a"), f.CompositionView("a", "1", "/content[at0001]"), f.CompositionView("b", "2")];
        set.Value.ShouldBe(expected);
        got.Value.ShouldBe(expected);
    }

    [Fact]
    public async Task GivenNoTags_WhenGot_ThenTheListIsEmpty()
    {
        Fixture f = await CreateFixtureAsync();

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBeEmpty();
        (await GetAsync(f.EhrId, Composition, f.CompositionVersionOne)).Value.ShouldBeEmpty();
        (await GetAsync(f.EhrId, Status, f.Status)).Value.ShouldBeEmpty();
        (await GetAsync(f.EhrId, Status, f.StatusVersionOne)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTagsOnAVersionAndOnItsComposition_WhenGot_ThenTheListsAreIndependentAndNameTheirTargets()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("container"));
        await SetAsync(f.EhrId, Composition, f.CompositionVersionOne, In("version", "v"));

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("container")]);
        (await GetAsync(f.EhrId, Composition, f.CompositionVersionOne)).Value.ShouldBe([f.CompositionVersionView("version", "v")]);
    }

    [Fact]
    public async Task GivenTagsOnTheEhrStatus_WhenSetAndGot_ThenTheyAreStoredOnItsContainerAndVersion()
    {
        Fixture f = await CreateFixtureAsync();

        await SetAsync(f.EhrId, Status, f.Status, In("status", "container"));
        await SetAsync(f.EhrId, Status, f.StatusVersionOne, In("status", "version", "/subject"));

        (await GetAsync(f.EhrId, Status, f.Status)).Value.ShouldBe([f.StatusView("status", "container")]);
        (await GetAsync(f.EhrId, Status, f.StatusVersionOne)).Value.ShouldBe([f.StatusVersionView("status", "version", "/subject")]);
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenExistingTags_WhenSetAgain_ThenTheListIsReplacedAndAnEmptyListRemovesAll()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("old"), In("kept", "before"));

        (await SetAsync(f.EhrId, Composition, f.Composition, In("kept", "after"), In("new"))).Value
            .ShouldBe([f.CompositionView("kept", "after"), f.CompositionView("new")]);
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.Count.ShouldBe(2);

        (await SetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBeEmpty();
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAnEmptyTargetPath_WhenSet_ThenItMeansTheWholeTargetAndIsStoredAsNone()
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(f.EhrId, Status, f.Status, In("k", "v", string.Empty));

        set.Value.ShouldBe([f.StatusView("k", "v", null)]);
        (await ListEhrAsync(f.EhrId)).Value.ShouldBe([f.StatusView("k", "v", null)]);
    }

    [Fact]
    public async Task GivenAnEmptyAndAnAbsentTargetPathOfOneKey_WhenSet_ThenTheyAreDuplicates()
    {
        Fixture f = await CreateFixtureAsync();

        OpenEhrResult<IReadOnlyList<ItemTagView>> set = await SetAsync(f.EhrId, Status, f.Status, In("k", "1", string.Empty), In("k", "2"));

        ShouldBeInvalid(set.Problem, "tags[1]: Another tag has the same key and target_path.");
    }

    [Fact]
    public async Task GivenSeveralTargetPathsOfOneKey_WhenDeletedByThatKey_ThenAllAreRemovedFromThatTargetAndTheCountIsReturned()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("risk"), In("risk", null, "/a"), In("risk", "v", "/b"), In("other"));
        await SetAsync(f.EhrId, Composition, f.CompositionVersionOne, In("risk"));

        OpenEhrResult<ItemTagsDeleted> deleted = await DeleteAsync(f.EhrId, Composition, f.Composition, "risk");

        deleted.Value.ShouldBe(new ItemTagsDeleted(3));
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("other")]);
        (await GetAsync(f.EhrId, Composition, f.CompositionVersionOne)).Value.ShouldBe([f.CompositionVersionView("risk")]);
    }

    [Fact]
    public async Task GivenNoTagWithTheKey_WhenDeleted_ThenNotFoundWithTheFixedSentence()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("risk"));

        // The key is compared as given, ordinally: nothing is trimmed or case-folded.
        foreach (string key in (string[])["Risk", "risk ", "absent", string.Empty])
        {
            (await DeleteAsync(f.EhrId, Composition, f.Composition, key)).Problem
                .ShouldBe(new OpenEhrProblem.NotFound("The target has no tag with this key."));
        }

        (await DeleteAsync(f.EhrId, Composition, f.CompositionVersionOne, "risk")).Problem
            .ShouldBe(new OpenEhrProblem.NotFound("The target has no tag with this key."));
        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("risk")]);
    }

    [Fact]
    public async Task GivenTagsOnSeveralTargets_WhenListedForTheEhr_ThenTheyAreFilteredByEachParameterAndTheirCombination()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("risk", "high", "/a"), In("note"));
        await SetAsync(f.EhrId, Composition, f.CompositionVersionOne, In("risk", "low"));
        await SetAsync(f.EhrId, Status, f.Status, In("risk", "high"));

        (await ListEhrAsync(f.EhrId)).Value.Count.ShouldBe(4);
        (await ListEhrAsync(f.EhrId, key: "risk")).Value.Count.ShouldBe(3);
        (await ListEhrAsync(f.EhrId, value: "high")).Value.Count.ShouldBe(2);
        (await ListEhrAsync(f.EhrId, targetPath: "/a")).Value.ShouldBe([f.CompositionView("risk", "high", "/a")]);
        (await ListEhrAsync(f.EhrId, key: "risk", value: "low")).Value.ShouldBe([f.CompositionVersionView("risk", "low")]);
        (await ListEhrAsync(f.EhrId, key: "risk", value: "high", targetPath: "/a")).Value
            .ShouldBe([f.CompositionView("risk", "high", "/a")]);
        (await ListEhrAsync(f.EhrId, key: "RISK")).Value.ShouldBeEmpty();
        (await ListEhrAsync(f.EhrId, key: "note", value: "x")).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenEmptyStringFilters_WhenListedForTheEhr_ThenTheyAreTreatedAsAbsent()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("a", "1"), In("b"));

        (await ListEhrAsync(f.EhrId, key: string.Empty, value: string.Empty, targetPath: string.Empty)).Value.Count.ShouldBe(2);
        (await ListEhrAsync(f.EhrId, key: "a", value: string.Empty)).Value.ShouldBe([f.CompositionView("a", "1")]);
    }

    [Fact]
    public async Task GivenAnEhrWithoutTags_WhenListedForTheEhr_ThenTheListIsEmpty()
    {
        Fixture f = await CreateFixtureAsync();

        (await ListEhrAsync(f.EhrId)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTheTagsOfAnotherEhr_WhenListedForTheEhr_ThenTheyAreNotIncluded()
    {
        Fixture f = await CreateFixtureAsync();
        Fixture other = await CreateFixtureAsync();
        await SetAsync(other.EhrId, Composition, other.Composition, In("theirs"));

        (await ListEhrAsync(f.EhrId)).Value.ShouldBeEmpty();
        (await ListEhrAsync(other.EhrId)).Value.ShouldBe([other.CompositionView("theirs")]);
    }

    [Fact]
    public async Task GivenALogicallyDeletedComposition_WhenItsTagsAreUsed_ThenTheyCanStillBeSetAndRead()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("before"));
        VersionView deletion = await App.DeleteCompositionAsync(Tenant, f.EhrId, ObjectVersionId.Parse(f.CompositionVersionOne));
        deletion.IsDeleted.ShouldBeTrue();

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("before")]);
        (await SetAsync(f.EhrId, Composition, f.Composition, In("before"), In("after"))).Value.Count.ShouldBe(2);
        (await SetAsync(f.EhrId, Composition, deletion.Uid.Value!, In("on-deletion"))).Value.Single().Target.ShouldBe(deletion.Uid.Value);
    }

    [Fact]
    public async Task GivenANewVersion_WhenTheTagsOfTheCompositionAndItsFirstVersionAreRead_ThenTheyAreUnchanged()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("container"));
        await SetAsync(f.EhrId, Composition, f.CompositionVersionOne, In("one"));
        VersionView second = await App.UpdateCompositionAsync(Tenant, f.EhrId, ObjectVersionId.Parse(f.CompositionVersionOne));

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("container")]);
        (await GetAsync(f.EhrId, Composition, f.CompositionVersionOne)).Value.ShouldBe([f.CompositionVersionView("one")]);
        (await GetAsync(f.EhrId, Composition, second.Uid.Value!)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenTagsOfOneTenant_WhenAnotherTenantUsesTheSameIds_ThenItIsEhrNotFoundForEveryRequest()
    {
        Fixture f = await CreateFixtureAsync();
        await SetAsync(f.EhrId, Composition, f.Composition, In("mine"));

        (await GetAsync(f.EhrId, Composition, f.Composition, OtherTenant)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(f.EhrId));
        (await DeleteAsync(f.EhrId, Composition, f.Composition, "mine", OtherTenant)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(f.EhrId));
        (await ListEhrAsync(f.EhrId, tenant: OtherTenant)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(f.EhrId));
        (await SetHandler.HandleAsync(
            new SetItemTagsCommand(OtherTenant, f.EhrId, Composition, f.Composition, [In("theirs")]), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(f.EhrId));

        (await GetAsync(f.EhrId, Composition, f.Composition)).Value.ShouldBe([f.CompositionView("mine")]);
    }

    [Fact]
    public async Task GivenAnEhrOfAnotherTenant_WhenItsTargetIsUsed_ThenItIsEhrNotFoundForTheTenantWithoutIt()
    {
        Fixture theirs = await CreateFixtureAsync(OtherTenant);

        (await GetAsync(theirs.EhrId, Composition, theirs.Composition)).Problem.ShouldBe(new OpenEhrProblem.EhrNotFound(theirs.EhrId));
        (await GetAsync(theirs.EhrId, Composition, theirs.Composition, OtherTenant)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenACanceledToken_WhenAnyRequestIsHandled_ThenItIsCanceled()
    {
        Fixture f = await CreateFixtureAsync();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => GetHandler.HandleAsync(new GetItemTagsQuery(Tenant, f.EhrId, Composition, f.Composition), canceled.Token));
        await Should.ThrowAsync<OperationCanceledException>(
            () => SetHandler.HandleAsync(new SetItemTagsCommand(Tenant, f.EhrId, Composition, f.Composition, [In("k")]), canceled.Token));
        await Should.ThrowAsync<OperationCanceledException>(
            () => DeleteHandler.HandleAsync(new DeleteItemTagCommand(Tenant, f.EhrId, Composition, f.Composition, "k"), canceled.Token));
        await Should.ThrowAsync<OperationCanceledException>(
            () => ListEhrHandler.HandleAsync(new ListEhrItemTagsQuery(Tenant, f.EhrId, null, null, null), canceled.Token));
    }

    [Fact]
    public async Task GivenNullRequestMembers_WhenHandled_ThenItThrowsArgumentNullException()
    {
        Fixture f = await CreateFixtureAsync();

        await Should.ThrowAsync<ArgumentNullException>(() => GetHandler.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => SetHandler.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => DeleteHandler.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => ListEhrHandler.HandleAsync(null!, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => GetAsync(f.EhrId, Composition, null!));
        await Should.ThrowAsync<ArgumentNullException>(
            () => SetHandler.HandleAsync(new SetItemTagsCommand(Tenant, f.EhrId, Composition, f.Composition, null!), CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(() => DeleteAsync(f.EhrId, Composition, f.Composition, null!));
    }
}
