// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>Handles <see cref="GetCompositionQuery"/>.</summary>
public sealed class GetCompositionHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetCompositionQuery, OpenEhrResult<VersionView>>
{
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<VersionView>> HandleAsync(GetCompositionQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        OpenEhrResult<CompositionId> id = Parse(request.UidBasedId);
        if (!id.IsSuccess)
        {
            return id.Problem;
        }

        if (VersionedObjectReader.ValidateSelector(id.Value.VersionUid, request.VersionAtTime) is { } invalid)
        {
            return invalid;
        }

        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, request.EhrId, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        if (id.Value.ObjectUid is not { } objectUid)
        {
            return new OpenEhrProblem.NotFound($"EHR '{request.EhrId:D}' has no composition version '{request.UidBasedId}'.");
        }

        OpenEhrResult<VersionedObjectRecord> composition = await _reader.GetVersionedObjectAsync(
            request.TenantId, ehr.Value, VersionedObjectKind.Composition, objectUid, cancellationToken);
        return composition.IsSuccess
            ? await _reader.GetVersionAsync(
                request.TenantId, composition.Value, id.Value.VersionUid, request.VersionAtTime, cancellationToken)
            : composition.Problem;
    }

    // A value with two (or more) '::' separators can only be an OBJECT_VERSION_ID (uuid::system_id::version) and names
    // one version; if it does not parse as one it is invalid, never a HIER_OBJECT_ID read of the latest version. A GUID,
    // or a HIER_OBJECT_ID with at most one separator whose root is a GUID, names the versioned object. A version uid
    // whose object id is not a GUID is well formed but can never exist here, so its object uid is null.
    private static OpenEhrResult<CompositionId> Parse(string uidBasedId)
    {
        ArgumentNullException.ThrowIfNull(uidBasedId);
        if (uidBasedId.Split("::").Length > 2)
        {
            return ObjectVersionId.TryParse(uidBasedId, out ObjectVersionId? versionUid)
                ? new CompositionId(Guid.TryParse(versionUid.ObjectIdPart, out Guid uid) ? uid : null, versionUid)
                : new OpenEhrProblem.Invalid([$"'{uidBasedId}' is not a valid version uid (uuid::system_id::version)."]);
        }

        if (Guid.TryParse(uidBasedId, out Guid objectUid)
            || (HierObjectId.TryParse(uidBasedId, out HierObjectId? hierId) && Guid.TryParse(hierId.Root, out objectUid)))
        {
            return new CompositionId(objectUid, null);
        }

        return new OpenEhrProblem.Invalid(
            [$"'{uidBasedId}' is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);
    }

    private sealed record CompositionId(Guid? ObjectUid, ObjectVersionId? VersionUid);
}