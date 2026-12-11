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
            return new OpenEhrProblem.NotFound("The EHR has no composition with this uid.");
        }

        OpenEhrResult<VersionedObjectRecord> composition = await _reader.GetVersionedObjectAsync(
            request.TenantId, ehr.Value, VersionedObjectKind.Composition, objectUid, cancellationToken);
        return composition.IsSuccess
            ? await _reader.GetVersionAsync(
                request.TenantId, composition.Value, id.Value.VersionUid, request.VersionAtTime, cancellationToken)
            : composition.Problem;
    }

    // A value with two (or more) '::' separators can only be an OBJECT_VERSION_ID (uuid::system_id::version) and names
    // one version; if it does not parse as one it is invalid, never a HIER_OBJECT_ID read of the latest version. Only a
    // bare UUID names a versioned object, and a UUID (a bare uid, or a version uid's object id) is accepted only in the
    // hyphenated 36-character D form, in either case (see UuidText: the 32-digit N form would alias the D form, and
    // Guid.TryParse would also accept braces, parentheses and surrounding whitespace, none of which is a UID). This
    // server mints composition uids as UUIDs without an extension, so a well-formed HIER_OBJECT_ID with a UUID root and
    // an extension (uuid::ext) is a uid that cannot exist here, which is "not found" (like a version uid whose object
    // id is not a D-form UUID), never the composition its root names. Both are carried as a null object uid, so the
    // EHR is still checked first. In particular, an extended HIER_OBJECT_ID whose root is a UUID in D or N form
    // names nothing this server can store, so after the EHR check its null selector yields NotFound; a bare N-form uid
    // remains Invalid because UuidText accepts only D form.
    private static OpenEhrResult<CompositionId> Parse(string uidBasedId)
    {
        ArgumentNullException.ThrowIfNull(uidBasedId);
        if (uidBasedId.Split("::").Length > 2)
        {
            return ObjectVersionId.TryParse(uidBasedId, out ObjectVersionId? versionUid)
                ? new CompositionId(UuidText.TryParse(versionUid.ObjectIdPart, out Guid uid) ? uid : null, versionUid)
                : new OpenEhrProblem.Invalid(["uid_based_id is not a valid version uid (uuid::system_id::version)."]);
        }

        if (UuidText.TryParse(uidBasedId, out Guid objectUid))
        {
            return new CompositionId(objectUid, null);
        }

        if (HierObjectId.TryParse(uidBasedId, out HierObjectId? hierId)
            && hierId.Extension is not null
            && IsUuidRoot(hierId.Root))
        {
            return new CompositionId(null, null);
        }

        return new OpenEhrProblem.Invalid(
            ["uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);
    }

    private static bool IsUuidRoot(string root) =>
        (root.Length == 36 && Guid.TryParseExact(root, "D", out _))
        || (root.Length == 32 && Guid.TryParseExact(root, "N", out _));

    private sealed record CompositionId(Guid? ObjectUid, ObjectVersionId? VersionUid);
}