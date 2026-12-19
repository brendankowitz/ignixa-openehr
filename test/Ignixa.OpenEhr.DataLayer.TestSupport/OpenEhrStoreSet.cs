// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// The storage ports of one store instance, as the contract suite uses them, and the two distinct tenants the test
/// owns. Both tenants are empty when the set is handed out; the suite uses no other tenant, so tests that share one
/// store (for example one SQL database) cannot see each other's data.
/// </summary>
public sealed record OpenEhrStoreSet(
    IOpenEhrUnitOfWork UnitOfWork,
    IEhrStore Ehrs,
    ISubjectLinkStore Subjects,
    IVersionedObjectStore VersionedObjects,
    IContributionStore Contributions,
    ITemplateStore Templates,
    IIngestionStore Ingestion,
    TenantId Tenant1,
    TenantId Tenant2)
{
    /// <summary>
    /// Gets <see cref="Templates"/> as an <see cref="ITemplateSummaryStore"/>, or null when the store does not implement
    /// that optional port. It is derived from <see cref="Templates"/>, as the application finds it, so it is always the
    /// same store.
    /// </summary>
    public ITemplateSummaryStore? TemplateSummaries => Templates as ITemplateSummaryStore;

    /// <summary>
    /// Gets <see cref="Ingestion"/> as an <see cref="IIngestionCheckpointStore"/>, or null when the store does not
    /// implement that optional port. Derived from <see cref="Ingestion"/>, as the application finds it, so it is always
    /// the same store.
    /// </summary>
    public IIngestionCheckpointStore? Checkpoints => Ingestion as IIngestionCheckpointStore;

    /// <summary>
    /// Gets <see cref="Templates"/> as an <see cref="IStoredQueryStore"/>, or null when the store does not implement that
    /// optional port. Derived from <see cref="Templates"/>, as the application finds it, so it is always the same store.
    /// </summary>
    public IStoredQueryStore? StoredQueries => Templates as IStoredQueryStore;

    /// <summary>
    /// Gets <see cref="VersionedObjects"/> as an <see cref="IItemTagStore"/>, or null when the store does not implement
    /// that optional port. Derived from <see cref="VersionedObjects"/>, as the application finds it, so it is always the
    /// same store.
    /// </summary>
    public IItemTagStore? ItemTags => VersionedObjects as IItemTagStore;

    /// <summary>
    /// Gets <see cref="VersionedObjects"/> as an <see cref="IFolderStore"/>, or null when the store does not implement that
    /// optional capability. Derived from <see cref="VersionedObjects"/>, as the application finds it for directory reads;
    /// directory writes also need <see cref="UnitOfWork"/> to be one.
    /// </summary>
    public IFolderStore? Folders => VersionedObjects as IFolderStore;

    /// <summary>
    /// Gets <see cref="Templates"/> as an <see cref="ITemplateLifecycle"/>, or null when the store does not implement that
    /// optional port. Derived from <see cref="Templates"/>, as the application finds it, so it is always the same store.
    /// </summary>
    public ITemplateLifecycle? TemplateLifecycle => Templates as ITemplateLifecycle;

    /// <summary>
    /// Gets <see cref="UnitOfWork"/> as an <see cref="IEnforcesTemplateRevisions"/>, or null when it does not declare that
    /// capability. Derived from <see cref="UnitOfWork"/>, as the application finds it, so it is always the same unit of work.
    /// </summary>
    public IEnforcesTemplateRevisions? TemplateRevisions => UnitOfWork as IEnforcesTemplateRevisions;

    /// <summary>
    /// Gets <see cref="Ingestion"/> as an <see cref="IIngestionReceiptQuery"/>, or null when the store does not implement
    /// that optional port. Derived from <see cref="Ingestion"/>, as the application finds it.
    /// </summary>
    public IIngestionReceiptQuery? ReceiptQuery => Ingestion as IIngestionReceiptQuery;

    /// <summary>
    /// Gets <see cref="UnitOfWork"/> as an <see cref="IPhysicalDelete"/>, or null when the store does not implement that
    /// optional capability. Derived from <see cref="UnitOfWork"/>, as the application finds it.
    /// </summary>
    public IPhysicalDelete? PhysicalDelete => UnitOfWork as IPhysicalDelete;

    /// <summary>
    /// Gets the AQL executor over the same store, or null when the DataLayer does not supply one; only a DataLayer that
    /// runs <see cref="AqlExecutorContractTests"/> must set it.
    /// </summary>
    public IAqlExecutor? Aql { get; init; }
}
