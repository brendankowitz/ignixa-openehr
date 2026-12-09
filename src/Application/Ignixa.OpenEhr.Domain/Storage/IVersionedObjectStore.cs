// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// Reads versioned objects and their versions. Every lookup is scoped to (tenant, EHR): an object of another EHR or
/// tenant is "not found". Returned RM objects are independent copies. Implementations are singletons and must be
/// thread-safe (see <see cref="ITemplateStore"/>).
/// </summary>
public interface IVersionedObjectStore
{
    /// <summary>Gets the versioned object, or null if the EHR has none with <paramref name="uid"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<VersionedObjectRecord?> GetVersionedObjectAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken);

    /// <summary>Gets the latest version, or null if the versioned object does not exist.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<VersionRecord?> GetLatestVersionAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the version whose uid equals <paramref name="versionUid"/> exactly, or null if there is none in the EHR.
    /// Uids are compared ordinally, as whole strings: the object id and the creating system id must match the stored
    /// uid character for character. Every stored object id is the canonical lower-case <c>D</c> form of a UUID
    /// (<see cref="VersionWrite"/> accepts no other), so callers pass that form, and a creating system id in another case
    /// names no version. <paramref name="versionUid"/>'s value is read once. A valid OBJECT_VERSION_ID that cannot name a
    /// stored version is not an error but null: one whose object id is not a lower-case <c>D</c>-form UUID (an ISO OID,
    /// an internet id, which is how the RM reads the hyphenless <c>N</c> form, or a UUID in upper case), or that is a
    /// branch version (<c>trunk.branch.version</c>), since only trunk versions of UUID-identified objects are stored.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value; or <paramref name="versionUid"/>'s value is null or not a valid
    /// OBJECT_VERSION_ID (<see cref="ObjectVersionId.TryParse"/>).
    /// </exception>
    Task<VersionRecord?> GetVersionAsync(
        TenantId tenantId, Guid ehrId, ObjectVersionId versionUid, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the version with the greatest <see cref="VersionRecord.TimeCommitted"/> not after <paramref name="time"/>,
    /// or null if there is none. Versions committed at the same instant are told apart by
    /// <see cref="VersionRecord.Version"/>: the highest one is returned.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<VersionRecord?> GetVersionAtTimeAsync(
        TenantId tenantId, Guid ehrId, Guid uid, DateTimeOffset time, CancellationToken cancellationToken);

    /// <summary>Gets all versions ordered by <see cref="VersionRecord.Version"/> ascending; empty if the object is unknown.</summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<IReadOnlyList<VersionRecord>> GetVersionsAsync(
        TenantId tenantId, Guid ehrId, Guid uid, CancellationToken cancellationToken);
}
