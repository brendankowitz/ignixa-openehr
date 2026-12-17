// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using NSubstitute;

namespace Ignixa.OpenEhr.Application.Tests.Tags;

/// <summary>
/// A store that does not implement <see cref="IItemTagStore"/> answers every item tag request 501 with the same fixed
/// sentence, before the request is read: nothing is validated, read or written.
/// </summary>
public sealed class ItemTagStoreSupportTests
{
    private const string NotSupported = "This server's storage does not support item tags.";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;

    private readonly IEhrStore _ehrs = Substitute.For<IEhrStore>();
    private readonly IVersionedObjectStore _versionedObjects = Substitute.For<IVersionedObjectStore>();

    [Fact]
    public async Task GivenAStoreWithoutTheItemTagPort_WhenAnyRequestIsHandled_ThenNotSupportedAndNothingIsRead()
    {
        // Every input is invalid, so the answer shows the port is checked before the uid, the body and the EHR.
        var ehrId = Guid.NewGuid();
        ItemTagInput[] invalid = [new ItemTagInput(null, string.Empty, "not a path")];
        var expected = new OpenEhrProblem.NotSupported(NotSupported);

        (await new GetItemTagsHandler(_ehrs, _versionedObjects)
            .HandleAsync(new GetItemTagsQuery(Tenant, ehrId, VersionedObjectKind.Composition, "not-a-uid"), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new SetItemTagsHandler(_ehrs, _versionedObjects)
            .HandleAsync(new SetItemTagsCommand(Tenant, ehrId, VersionedObjectKind.EhrStatus, "not-a-uid", invalid), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new DeleteItemTagHandler(_ehrs, _versionedObjects)
            .HandleAsync(new DeleteItemTagCommand(Tenant, ehrId, VersionedObjectKind.Composition, "not-a-uid", "k"), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new ListEhrItemTagsHandler(_versionedObjects)
            .HandleAsync(new ListEhrItemTagsQuery(Tenant, ehrId, "k", "v", "/p"), CancellationToken.None))
            .Problem.ShouldBe(expected);

        _ehrs.ReceivedCalls().ShouldBeEmpty();
        _versionedObjects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAStoreWithoutTheItemTagPort_WhenRequestMembersAreNull_ThenNotSupportedRatherThanAThrow()
    {
        var ehrId = Guid.NewGuid();
        var expected = new OpenEhrProblem.NotSupported(NotSupported);

        (await new GetItemTagsHandler(_ehrs, _versionedObjects)
            .HandleAsync(new GetItemTagsQuery(Tenant, ehrId, VersionedObjectKind.Composition, null!), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new SetItemTagsHandler(_ehrs, _versionedObjects)
            .HandleAsync(new SetItemTagsCommand(Tenant, ehrId, VersionedObjectKind.Composition, null!, null!), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new SetItemTagsHandler(_ehrs, _versionedObjects)
            .HandleAsync(new SetItemTagsCommand(Tenant, ehrId, VersionedObjectKind.Composition, "uid", null!), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new DeleteItemTagHandler(_ehrs, _versionedObjects)
            .HandleAsync(new DeleteItemTagCommand(Tenant, ehrId, VersionedObjectKind.Composition, null!, null!), CancellationToken.None))
            .Problem.ShouldBe(expected);
        (await new DeleteItemTagHandler(_ehrs, _versionedObjects)
            .HandleAsync(new DeleteItemTagCommand(Tenant, ehrId, VersionedObjectKind.Composition, "uid", null!), CancellationToken.None))
            .Problem.ShouldBe(expected);

        _ehrs.ReceivedCalls().ShouldBeEmpty();
        _versionedObjects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task GivenAStoreWithTheItemTagPort_WhenAnyRequestIsHandled_ThenTheStoreIsTheOneThatWasInjected()
    {
        var store = Substitute.For<IVersionedObjectStore, IItemTagStore>();
        var tags = (IItemTagStore)store;
        tags.ListByEhrAsync(Tenant, Arg.Any<Guid>(), Arg.Any<Domain.Tags.ItemTagFilter>(), Arg.Any<CancellationToken>())
            .Returns(new Domain.Tags.ItemTagResult.TagList([]));

        OpenEhrResult<IReadOnlyList<ItemTagView>> result = await new ListEhrItemTagsHandler(store)
            .HandleAsync(new ListEhrItemTagsQuery(Tenant, Guid.NewGuid(), "k", string.Empty, null), CancellationToken.None);

        result.Value.ShouldBeEmpty();
        await tags.Received(1).ListByEhrAsync(
            Tenant,
            Arg.Any<Guid>(),
            Arg.Is<Domain.Tags.ItemTagFilter>(filter => filter == new Domain.Tags.ItemTagFilter("k", null, null)),
            Arg.Any<CancellationToken>());
    }
}
