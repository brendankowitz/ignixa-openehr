// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Whether the storage stores the EHR directory: found by type checks on the injected instances, as the item tag port is,
/// so the directory comes from the same store as the versioned objects and commits. A read needs the
/// <see cref="IVersionedObjectStore"/> to be an <see cref="IFolderStore"/>; a write needs the
/// <see cref="IOpenEhrUnitOfWork"/> to be one too, since only such a unit of work keeps the EHR's directory link and may be
/// given a FOLDER version. A decorator keeps the capability only when it implements it itself.
/// </summary>
internal static class DirectoryCapability
{
    /// <summary>The message of the <see cref="OpenEhrProblem.NotSupported"/> of every directory request without the capability.</summary>
    public const string NotSupported = "This server's storage does not support the EHR directory.";

    /// <summary>The message of the <see cref="OpenEhrProblem.NotFound"/> for an EHR that has no directory.</summary>
    public const string NoDirectory = "The EHR has no directory.";

    /// <summary>Returns the store's directory capability for reads, or null when it has none.</summary>
    public static IFolderStore? ForReads(IVersionedObjectStore versionedObjects) => versionedObjects as IFolderStore;

    /// <summary>Returns the store's directory capability for writes, or null when the store or the unit of work lacks it.</summary>
    public static IFolderStore? ForWrites(IVersionedObjectStore versionedObjects, IOpenEhrUnitOfWork unitOfWork) =>
        unitOfWork is IFolderStore ? versionedObjects as IFolderStore : null;

    /// <summary>
    /// Answers a request for the directory of an EHR whose directory was not found: <see cref="OpenEhrProblem.EhrNotFound"/>
    /// when the EHR does not exist, otherwise <see cref="OpenEhrProblem.NotFound"/> (<see cref="NoDirectory"/>).
    /// </summary>
    public static async Task<OpenEhrProblem> MissingAsync(IEhrStore ehrs, TenantId tenantId, Guid ehrId, CancellationToken cancellationToken) =>
        await ehrs.GetAsync(tenantId, ehrId, cancellationToken) is null
            ? new OpenEhrProblem.EhrNotFound(ehrId)
            : new OpenEhrProblem.NotFound(NoDirectory);
}
