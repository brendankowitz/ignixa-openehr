// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.EhrDirectory;

/// <summary>
/// Handles <see cref="GetDirectoryQuery"/>. The answers come in this order, the first that applies being the answer: a
/// storage without the directory capability is <see cref="OpenEhrProblem.NotSupported"/>, before anything is read; a
/// malformed version uid, or one together with a time, is <see cref="OpenEhrProblem.Invalid"/>; an unknown EHR is
/// <see cref="OpenEhrProblem.EhrNotFound"/>; an EHR without a directory, a version uid that names no version of it (or a
/// deletion), a time before the directory existed, and a path that names no folder (or more than one) are
/// <see cref="OpenEhrProblem.NotFound"/>. The texts are fixed and quote no uid, time or path.
/// </summary>
public sealed class GetDirectoryHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetDirectoryQuery, OpenEhrResult<DirectoryView>>
{
    // The NotFound messages of a path that names no folder of the version, and of an exact version uid naming a deletion.
    private const string NoFolderAtPath = "The directory has no folder at this path.";
    private const string DeletedVersion = "The directory version with this uid is a deletion.";

    private readonly IFolderStore? _folders = DirectoryCapability.ForReads(versionedObjects);
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<DirectoryView>> HandleAsync(GetDirectoryQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_folders is null)
        {
            return new OpenEhrProblem.NotSupported(DirectoryCapability.NotSupported);
        }

        ObjectVersionId? versionUid = request.VersionUid is null ? null : new ObjectVersionId { Value = request.VersionUid };
        if (VersionedObjectReader.ValidateSelector(versionUid, request.VersionAtTime) is { } invalid)
        {
            return invalid;
        }

        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, request.EhrId, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        if (await _folders.GetDirectoryUidAsync(request.TenantId, request.EhrId, cancellationToken) is not { } directoryUid)
        {
            return new OpenEhrProblem.NotFound(DirectoryCapability.NoDirectory);
        }

        OpenEhrResult<VersionedObjectRecord> directory = await _reader.GetVersionedObjectAsync(
            request.TenantId, ehr.Value, VersionedObjectKind.Folder, directoryUid, cancellationToken);
        if (!directory.IsSuccess)
        {
            return directory.Problem;
        }

        OpenEhrResult<VersionView> version = await _reader.GetVersionAsync(
            request.TenantId, directory.Value, versionUid, request.VersionAtTime, cancellationToken);
        return version.IsSuccess ? Select(version.Value, versionUid is not null, request.Path) : version.Problem;
    }

    private static OpenEhrResult<DirectoryView> Select(VersionView version, bool exact, string? path)
    {
        if (version.IsDeleted)
        {
            return exact ? new OpenEhrProblem.NotFound(DeletedVersion) : new DirectoryView(version, null);
        }

        Folder root = (Folder)version.Data!;
        return DirectoryRules.FindFolder(root, path) is { } folder
            ? new DirectoryView(version, folder)
            : new OpenEhrProblem.NotFound(NoFolderAtPath);
    }
}
