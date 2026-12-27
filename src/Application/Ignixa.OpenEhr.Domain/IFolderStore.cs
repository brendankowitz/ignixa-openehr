// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// Stores the EHR directory (ITS-REST EHR API DIRECTORY): the versioned FOLDER of an EHR (<c>EHR.directory</c>), kept as
/// a versioned object of kind <see cref="VersionedObjectKind.Folder"/> with the same versions, contributions and reads as
/// the other kinds. An optional capability of the store that implements <see cref="IVersionedObjectStore"/> and
/// <see cref="IOpenEhrUnitOfWork"/>: the application finds it on those instances (<c>versionedObjects as IFolderStore</c>
/// to read, and the unit of work too to write), and a store without it answers 501 for every directory operation. A
/// store that does not implement it is never given a FOLDER version to commit nor asked for one: the application refuses
/// first. Implementations are singletons and must be thread-safe (see <see cref="ITemplateStore"/>); data is
/// tenant-scoped.
/// </summary>
/// <remarks>
/// <para>
/// It is not in the <c>Ignixa.OpenEhr.Domain.Storage</c> namespace, whose interfaces every storage provider registers: a
/// store implements it once it subscribes to the DataLayer test support's opt-in <c>DirectoryStoreContractTests</c> suite.
/// </para>
/// <para>
/// The store keeps the link from each EHR to its directory, and sets it in the same lock or transaction that commits the
/// FOLDER create: an EHR has at most one directory, whatever its versions say, so a FOLDER create in an EHR that already
/// has one (also one whose latest version is a deletion) is <see cref="CommitResult.DirectoryAlreadyExists"/> and applies
/// nothing. The link is never removed by a logical delete: the directory's next version (an update after the deletion)
/// restores the same versioned object. A contribution is all or nothing, so one that holds a FOLDER create and any other
/// version the store refuses (a stale preceding version, a kind mismatch, a taken versioned object uid, or
/// <see cref="CommitResult.DirectoryAlreadyExists"/> for the FOLDER itself), in either order, leaves the EHR's link
/// unchanged (absent if it had none, the existing directory's if it had one) and stores none of the attempted FOLDER
/// object or version, the other versions or the contribution. A FOLDER version is checked like any other (the preceding
/// version, the kind, the commit time), and, like a COMPOSITION, requires a modifiable EHR
/// (<see cref="ContributionWrite.RequiresModifiableEhr"/>). A contribution holds at most one FOLDER version
/// (<see cref="ContributionWrite"/> refuses more on construction). Stored FOLDER content is read back as a <c>FOLDER</c>
/// (the kind decides the type, as for the other kinds).
/// </para>
/// <para>
/// A physical delete of an EHR's directory alone is not offered. A physical delete of the EHR itself
/// (<see cref="IPhysicalDelete"/>) removes the directory's versions and that EHR's link in the same lock or transaction:
/// otherwise the link would outlive the directory it names.
/// </para>
/// </remarks>
public interface IFolderStore : IVersionedObjectStore, IOpenEhrUnitOfWork
{
    /// <summary>
    /// Gets the uid of the EHR's directory (its FOLDER versioned object), or null when the EHR has none. An EHR that does
    /// not exist has none either: a caller that must tell the two apart checks the EHR first.
    /// </summary>
    /// <param name="tenantId">The tenant whose EHR it is.</param>
    /// <param name="ehrId">The EHR.</param>
    /// <param name="cancellationToken">The token to cancel the operation.</param>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<Guid?> GetDirectoryUidAsync(TenantId tenantId, Guid ehrId, CancellationToken cancellationToken);
}
