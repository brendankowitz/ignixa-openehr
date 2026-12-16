// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Argument guards that must fail through the returned task before any connection string is resolved, so they need
/// no database.
/// </summary>
public sealed class SqlServerOpenEhrStoreGuardTests
{
    private static readonly TenantId Tenant = new(1);
    private static readonly SourceVersionKey ReceiptKey = new(new SourceResourceKey("endpoint", "Observation", "1"), "1");

    private int _resolverCalls;

    [Fact]
    public void GivenNullResolver_WhenConstructing_ThenItThrowsArgumentNullException() =>
        Should.Throw<ArgumentNullException>(() => new SqlServerOpenEhrStore(null!));

    [Fact]
    public async Task GivenDefaultTenantId_WhenAnyPortMethodIsCalled_ThenItThrowsWithoutResolvingAConnection()
    {
        SqlServerOpenEhrStore store = CreateStore();
        TenantId none = default;
        var template = new TemplateRecord("t", "<template/>", null, null, DateTimeOffset.UnixEpoch);
        Func<Task>[] calls =
        [
            () => store.GetAsync(none, Guid.NewGuid(), CancellationToken.None),
            () => store.FindEhrIdAsync(none, new SubjectKey("ns", "id"), CancellationToken.None),
            () => store.GetVersionedObjectAsync(none, Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None),
            () => store.GetLatestVersionAsync(none, Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None),
            () => store.GetVersionAsync(none, Guid.NewGuid(), StoreTestRm.VersionUid(Guid.NewGuid(), 1), CancellationToken.None),
            () => store.GetVersionAtTimeAsync(none, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch, CancellationToken.None),
            () => store.GetVersionsAsync(none, Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None),
            () => store.GetAsync(none, Guid.NewGuid(), Guid.NewGuid(), CancellationToken.None),
            () => store.ExistsAsync(none, Guid.NewGuid(), CancellationToken.None),
            () => store.AddAsync(none, template, CancellationToken.None),
            () => store.GetAsync(none, "t", CancellationToken.None),
            () => store.ListAsync(none, CancellationToken.None),
            () => store.GetReceiptAsync(none, ReceiptKey, CancellationToken.None),
            () => store.RecordFailureAsync(none, ReceiptKey, "boom", 3, CancellationToken.None),
            () => store.GetAssociationAsync(none, ReceiptKey.Resource, CancellationToken.None),
            () => store.GetCheckpointAsync(none, "endpoint", CancellationToken.None),
        ];

        foreach (Func<Task> call in calls)
        {
            Task task = call();
            await Should.ThrowAsync<ArgumentException>(task);
        }

        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenNullArguments_WhenPortMethodsAreCalled_ThenTheyThrowArgumentNullExceptionWithoutResolvingAConnection()
    {
        SqlServerOpenEhrStore store = CreateStore();
        Func<Task>[] calls =
        [
            () => store.FindEhrIdAsync(Tenant, null!, CancellationToken.None),
            () => store.GetVersionAsync(Tenant, Guid.NewGuid(), null!, CancellationToken.None),
            () => store.AddAsync(Tenant, null!, CancellationToken.None),
            () => store.GetAsync(Tenant, (string)null!, CancellationToken.None),
            () => store.GetReceiptAsync(Tenant, null!, CancellationToken.None),
            () => store.RecordFailureAsync(Tenant, null!, "boom", 3, CancellationToken.None),
            () => store.RecordFailureAsync(Tenant, ReceiptKey, null!, 3, CancellationToken.None),
            () => store.GetAssociationAsync(Tenant, null!, CancellationToken.None),
            () => store.GetCheckpointAsync(Tenant, null!, CancellationToken.None),
        ];

        foreach (Func<Task> call in calls)
        {
            Task task = call();
            await Should.ThrowAsync<ArgumentNullException>(task);
        }

        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenMalformedVersionSelector_WhenGettingAVersion_ThenItThrowsArgumentExceptionWithoutResolvingAConnection()
    {
        SqlServerOpenEhrStore store = CreateStore();
        var selector = new ObjectVersionId { Value = $"{Guid.NewGuid():D}::test-system" };

        Task task = store.GetVersionAsync(Tenant, Guid.NewGuid(), selector, CancellationToken.None);

        (await Should.ThrowAsync<ArgumentException>(task)).ParamName.ShouldBe("versionUid");
        _resolverCalls.ShouldBe(0);
    }

    // The malformed-selector check comes first, as it does for an uncancelled token: a malformed selector is the caller's
    // error whatever the token says.
    [Fact]
    public async Task GivenCanceledTokenAndMalformedVersionSelector_WhenGettingAVersion_ThenItStillThrowsArgumentException()
    {
        SqlServerOpenEhrStore store = CreateStore();
        var selector = new ObjectVersionId { Value = $"{Guid.NewGuid():D}::test-system" };

        Task task = store.GetVersionAsync(Tenant, Guid.NewGuid(), selector, new CancellationToken(canceled: true));

        (await Should.ThrowAsync<ArgumentException>(task)).ParamName.ShouldBe("versionUid");
        _resolverCalls.ShouldBe(0);
    }

    // A selector whose object id is not a lower-case D-form UUID names no stored object, which the store answers without
    // a database call; a canceled token still wins over that answer.
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("0F8FAD5B-D9CB-469F-A165-70867728950E")]
    public async Task GivenCanceledTokenAndNonCanonicalObjectId_WhenGettingAVersion_ThenItIsCanceledWithoutResolvingAConnection(string objectId)
    {
        SqlServerOpenEhrStore store = CreateStore();
        ObjectVersionId selector = ObjectVersionId.Create(objectId, StoreTestRm.SystemId, 1);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        Exception? failure = await Record.ExceptionAsync(
            () => store.GetVersionAsync(Tenant, Guid.NewGuid(), selector, cancellation.Token));

        failure.ShouldBeAssignableTo<OperationCanceledException>()!.CancellationToken.ShouldBe(cancellation.Token);
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task GivenMaxAttemptsBelowOne_WhenRecordingFailure_ThenItThrowsWithoutResolvingAConnection(int maxAttempts)
    {
        SqlServerOpenEhrStore store = CreateStore();

        Task task = store.RecordFailureAsync(Tenant, ReceiptKey, "boom", maxAttempts, CancellationToken.None);

        await Should.ThrowAsync<ArgumentOutOfRangeException>(task);
        _resolverCalls.ShouldBe(0);
    }

    [Fact]
    public async Task GivenUnsupportedSubjectIdentity_WhenCommitting_ThenItRefusesWithoutResolvingAConnection()
    {
        SqlServerOpenEhrStore store = CreateStore();
        var key = new SubjectKey("private-namespace", "private-id");
        ContributionWrite write = TestWrites.CreateComposition(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch) with
        {
            ExpectedSubject = key,
            ExpectedSubjectLink = new SubjectLinkIdentity(key, "private-scheme", "private-type"),
        };

        var failure = await Should.ThrowAsync<NotSupportedException>(
            () => store.CommitAsync(Tenant, write, null, CancellationToken.None));

        failure.Message.ShouldNotContain("private-");
        _resolverCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("private-id ")]
    public async Task GivenInconsistentSubjectIdentity_WhenCommitting_ThenItThrowsBeforeAnyOtherCheck(string? expectedId)
    {
        SqlServerOpenEhrStore store = CreateStore();
        var key = new SubjectKey("private-namespace", "private-id");
        ContributionWrite write = TestWrites.CreateComposition(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UnixEpoch) with
        {
            ExpectedSubject = expectedId is null ? null : new SubjectKey(key.Namespace, expectedId),
            ExpectedSubjectLink = new SubjectLinkIdentity(key, "private-scheme", "private-type"),
        };

        var failure = await Should.ThrowAsync<ArgumentException>(
            () => store.CommitAsync(default, write, null, new CancellationToken(canceled: true)));

        failure.ParamName.ShouldBe("contribution");
        failure.Message.ShouldNotContain("private-");
        _resolverCalls.ShouldBe(0);
    }

    private SqlServerOpenEhrStore CreateStore() =>
        new(_ =>
        {
            _resolverCalls++;
            throw new InvalidOperationException("An argument guard resolved a connection.");
        });
}
