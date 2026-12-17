// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Stores the ITEM_TAGs of the tenant's compositions and EHR_STATUSes (ITS-REST EHR API tags): each target, a versioned
/// object or one of its versions, has its own list of tags. An optional port of the store that implements
/// <see cref="IVersionedObjectStore"/>: the application finds it on that store instance
/// (<c>versionedObjects as IItemTagStore</c>), and a store without it answers 501 for every item tag operation.
/// Implementations are singletons and must be thread-safe (see <see cref="ITemplateStore"/>); data is tenant-scoped, so
/// nothing one tenant does is seen by another.
/// </summary>
/// <remarks>
/// <para>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers: a
/// store implements it once it subscribes to the DataLayer test support's opt-in <c>ItemTagStoreContractTests</c> suite.
/// </para>
/// <para>
/// Every method checks, atomically with its read or write (under the tenant's lock or in one transaction), that the EHR
/// exists and that the target exists in that EHR with that kind (and, for a version target, that the version exists), and
/// answers <see cref="ItemTagResult.EhrNotFound"/> or <see cref="ItemTagResult.TargetNotFound"/> otherwise. A caller
/// therefore never checks first. A later physical delete of a target (not implemented yet) must remove the target's tags
/// in the same lock or transaction as the delete, so no tag outlives its target; for the in-memory store it must also
/// decrement the template reference count of each COMPOSITION version it removes (see <see cref="ITemplateLifecycle"/>).
/// </para>
/// <para>
/// Tags on a versioned object and tags on each of its versions are independent lists: committing a new version neither
/// moves nor copies tags, and the tags of version N stay on version N. Tags are metadata outside change control: they
/// create no versions, and a composition whose latest version is a deletion (it is logically deleted) can still be
/// tagged, and its tags read.
/// </para>
/// <para>
/// Lists come back in <see cref="ItemTagRecord.CanonicalOrder"/>. Keys, values and target paths compare ordinally, and a
/// store must keep their text exactly (a SQL store must use <c>nvarchar</c> columns, a case-sensitive binary collation
/// for them, and not rely on <c>=</c> ignoring trailing spaces).
/// </para>
/// </remarks>
public interface IItemTagStore
{
    /// <summary>The most tags one target holds.</summary>
    public const int MaxTagsPerTarget = 100;

    /// <summary>
    /// Replaces the whole list of <paramref name="target"/> by <paramref name="tags"/> (an empty list removes every tag),
    /// atomically: a reader sees the old list or the new one.
    /// </summary>
    /// <param name="tenantId">The tenant whose tags they are.</param>
    /// <param name="ehrId">The EHR the target belongs to.</param>
    /// <param name="target">The tagged versioned object or version.</param>
    /// <param name="tags">The new list; no two tags share a key and target path (ordinal), and at most <see cref="MaxTagsPerTarget"/>.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>
    /// <see cref="ItemTagResult.TagList"/> with the stored list in <see cref="ItemTagRecord.CanonicalOrder"/>; or
    /// <see cref="ItemTagResult.EhrNotFound"/> or <see cref="ItemTagResult.TargetNotFound"/>, with nothing changed.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value; <paramref name="tags"/> holds two tags with the same key and
    /// target path, or more than <see cref="MaxTagsPerTarget"/> (a programmer error, found before anything is checked or
    /// changed).
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="target"/>, <paramref name="tags"/> or one of its tags is null.</exception>
    Task<ItemTagResult> ReplaceAsync(
        TenantId tenantId,
        Guid ehrId,
        ItemTagTarget target,
        IReadOnlyList<ItemTag> tags,
        CancellationToken cancellationToken);

    /// <summary>Lists the tags of <paramref name="target"/>, in <see cref="ItemTagRecord.CanonicalOrder"/>.</summary>
    /// <param name="tenantId">The tenant whose tags they are.</param>
    /// <param name="ehrId">The EHR the target belongs to.</param>
    /// <param name="target">The versioned object or version whose own tags are listed.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>
    /// <see cref="ItemTagResult.TagList"/> (empty when the target has none); or <see cref="ItemTagResult.EhrNotFound"/> or
    /// <see cref="ItemTagResult.TargetNotFound"/>.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    Task<ItemTagResult> ListAsync(TenantId tenantId, Guid ehrId, ItemTagTarget target, CancellationToken cancellationToken);

    /// <summary>
    /// Removes every tag of <paramref name="target"/> whose key equals <paramref name="key"/> (ordinal), whatever its
    /// target path; the tags of other targets with that key are untouched.
    /// </summary>
    /// <param name="tenantId">The tenant whose tags they are.</param>
    /// <param name="ehrId">The EHR the target belongs to.</param>
    /// <param name="target">The versioned object or version whose tags are removed.</param>
    /// <param name="key">The key to remove.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns>
    /// <see cref="ItemTagResult.TagList"/> with the tags that were removed; or <see cref="ItemTagResult.EhrNotFound"/>,
    /// <see cref="ItemTagResult.TargetNotFound"/> or, when the target has no tag with that key,
    /// <see cref="ItemTagResult.KeyNotFound"/> (checked in that order), with nothing changed.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> or <paramref name="key"/> is null.</exception>
    Task<ItemTagResult> DeleteAsync(
        TenantId tenantId, Guid ehrId, ItemTagTarget target, string key, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the tags of every target in the EHR, versioned objects and versions of compositions and EHR_STATUSes alike,
    /// that match <paramref name="filter"/>, in <see cref="ItemTagRecord.CanonicalOrder"/>.
    /// </summary>
    /// <param name="tenantId">The tenant whose tags they are.</param>
    /// <param name="ehrId">The EHR whose targets' tags are listed.</param>
    /// <param name="filter">The key, value and target path each tag must have; a null one matches any.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <returns><see cref="ItemTagResult.TagList"/> (empty when none match); or <see cref="ItemTagResult.EhrNotFound"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="filter"/> is null.</exception>
    Task<ItemTagResult> ListByEhrAsync(TenantId tenantId, Guid ehrId, ItemTagFilter filter, CancellationToken cancellationToken);
}
