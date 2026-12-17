// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Tags;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Application.Tests.Tags;

/// <summary>
/// The four item tag handlers over the harness's in-memory store, and an EHR with a composition to tag. Tenant 1
/// (<see cref="Tenant"/>) owns the EHR; tenant 2 (<see cref="OtherTenant"/>) has none.
/// </summary>
public abstract class ItemTagTestBase
{
    protected static readonly TenantId Tenant = ApplicationHarness.TenantA;
    protected static readonly TenantId OtherTenant = ApplicationHarness.TenantB;

    protected ItemTagTestBase()
    {
        GetHandler = new GetItemTagsHandler(App.Store, App.Store);
        SetHandler = new SetItemTagsHandler(App.Store, App.Store);
        DeleteHandler = new DeleteItemTagHandler(App.Store, App.Store);
        ListEhrHandler = new ListEhrItemTagsHandler(App.Store);
    }

    protected ApplicationHarness App { get; } = new();

    protected GetItemTagsHandler GetHandler { get; }

    protected SetItemTagsHandler SetHandler { get; }

    protected DeleteItemTagHandler DeleteHandler { get; }

    protected ListEhrItemTagsHandler ListEhrHandler { get; }

    protected static ItemTagInput In(string? key, string? value = null, string? targetPath = null) => new(key, value, targetPath);

    /// <summary>Asserts <paramref name="problem"/> is <see cref="OpenEhrProblem.Invalid"/> with exactly <paramref name="errors"/>.</summary>
    protected static void ShouldBeInvalid(OpenEhrProblem problem, params string[] errors) =>
        problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(errors);

    /// <summary>Creates an EHR (status version 1) and a composition (version 1) in <paramref name="tenant"/>.</summary>
    protected async Task<Fixture> CreateFixtureAsync(TenantId? tenant = null)
    {
        TenantId owner = tenant ?? Tenant;
        EhrView ehr = await App.CreateEhrAsync(owner);
        VersionView composition = await App.CreateCompositionAsync(owner, ehr.EhrId);
        return new Fixture(
            ehr.EhrId,
            Guid.Parse(ehr.EhrStatus.Uid.ObjectIdPart),
            Guid.Parse(composition.Uid.ObjectIdPart),
            ehr.EhrStatus.Uid.Value!,
            composition.Uid.Value!);
    }

    protected Task<OpenEhrResult<IReadOnlyList<ItemTagView>>> SetAsync(
        Guid ehrId, VersionedObjectKind kind, string uidBasedId, params ItemTagInput[] tags) =>
        SetHandler.HandleAsync(new SetItemTagsCommand(Tenant, ehrId, kind, uidBasedId, tags), CancellationToken.None);

    protected Task<OpenEhrResult<IReadOnlyList<ItemTagView>>> GetAsync(
        Guid ehrId, VersionedObjectKind kind, string uidBasedId, TenantId? tenant = null) =>
        GetHandler.HandleAsync(new GetItemTagsQuery(tenant ?? Tenant, ehrId, kind, uidBasedId), CancellationToken.None);

    protected Task<OpenEhrResult<ItemTagsDeleted>> DeleteAsync(
        Guid ehrId, VersionedObjectKind kind, string uidBasedId, string key, TenantId? tenant = null) =>
        DeleteHandler.HandleAsync(new DeleteItemTagCommand(tenant ?? Tenant, ehrId, kind, uidBasedId, key), CancellationToken.None);

    protected Task<OpenEhrResult<IReadOnlyList<ItemTagView>>> ListEhrAsync(
        Guid ehrId, string? key = null, string? value = null, string? targetPath = null, TenantId? tenant = null) =>
        ListEhrHandler.HandleAsync(
            new ListEhrItemTagsQuery(tenant ?? Tenant, ehrId, key, value, targetPath), CancellationToken.None);

    /// <summary>An EHR with its EHR_STATUS and one composition, all at version 1.</summary>
    protected sealed record Fixture(Guid EhrId, Guid StatusUid, Guid CompositionUid, string StatusVersionOne, string CompositionVersionOne)
    {
        public string Composition => CompositionUid.ToString("D");

        public string Status => StatusUid.ToString("D");

        public ItemTagView CompositionView(string key, string? value = null, string? targetPath = null) =>
            new(key, value, targetPath, Composition, VersionedObjectKind.Composition, EhrId);

        public ItemTagView CompositionVersionView(string key, string? value = null, string? targetPath = null) =>
            new(key, value, targetPath, CompositionVersionOne, VersionedObjectKind.Composition, EhrId);

        public ItemTagView StatusView(string key, string? value = null, string? targetPath = null) =>
            new(key, value, targetPath, Status, VersionedObjectKind.EhrStatus, EhrId);

        public ItemTagView StatusVersionView(string key, string? value = null, string? targetPath = null) =>
            new(key, value, targetPath, StatusVersionOne, VersionedObjectKind.EhrStatus, EhrId);
    }
}
