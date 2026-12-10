// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;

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

    private SqlServerOpenEhrStore CreateStore() =>
        new(_ =>
        {
            _resolverCalls++;
            return "Server=unused.invalid;Database=unused;Connect Timeout=1;";
        });
}
