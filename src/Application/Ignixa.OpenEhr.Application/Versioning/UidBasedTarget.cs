// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// A client's <c>uid_based_id</c> path segment (a composition's or an EHR_STATUS's): either the uid of a versioned object
/// (<see cref="VersionUid"/> null) or a version uid. <see cref="ObjectUid"/> is the stored object it names, or null when it
/// can name none here (see <see cref="Parse"/>).
/// </summary>
/// <param name="ObjectUid">The versioned object uid, or null for a uid that cannot exist on this server.</param>
/// <param name="VersionUid">The version uid as the client wrote it, or null when the value names a versioned object.</param>
internal sealed record UidBasedTarget(Guid? ObjectUid, ObjectVersionId? VersionUid)
{
    // A value with two (or more) '::' separators can only be an OBJECT_VERSION_ID (uuid::system_id::version) and names
    // one version; if it does not parse as one it is invalid, never a HIER_OBJECT_ID read of the latest version. Only a
    // bare UUID names a versioned object, and a UUID (a bare uid, or a version uid's object id) is accepted only in the
    // hyphenated 36-character D form, in either case (see UuidText: the 32-digit N form would alias the D form, and
    // Guid.TryParse would also accept braces, parentheses, whitespace and 0x/+ inside a group, none of which is a UID).
    // This server mints composition uids as UUIDs without an extension, so a well-formed HIER_OBJECT_ID with a UUID root and
    // an extension (uuid::ext) is a uid that cannot exist here, which is "not found" (like a version uid whose object
    // id is not a D-form UUID), never the composition its root names. Both are carried as a null object uid, so the
    // EHR is still checked first. In particular, an extended HIER_OBJECT_ID whose root is a UUID in D or N form
    // names nothing this server can store, so after the EHR check its null selector yields NotFound; a bare N-form uid
    // remains Invalid because UuidText accepts only D form.
    public static OpenEhrResult<UidBasedTarget> Parse(string uidBasedId)
    {
        ArgumentNullException.ThrowIfNull(uidBasedId);
        if (uidBasedId.Split("::").Length > 2)
        {
            return ObjectVersionId.TryParse(uidBasedId, out ObjectVersionId? versionUid)
                ? new UidBasedTarget(UuidText.TryParse(versionUid.ObjectIdPart, out Guid uid) ? uid : null, versionUid)
                : new OpenEhrProblem.Invalid(["uid_based_id is not a valid version uid (uuid::system_id::version)."]);
        }

        if (UuidText.TryParse(uidBasedId, out Guid objectUid))
        {
            return new UidBasedTarget(objectUid, null);
        }

        if (HierObjectId.TryParse(uidBasedId, out HierObjectId? hierId)
            && hierId.Extension is not null
            && IsUuidRoot(hierId.Root))
        {
            return new UidBasedTarget(null, null);
        }

        return new OpenEhrProblem.Invalid(
            ["uid_based_id is neither a version uid (uuid::system_id::version) nor a versioned object uid (a UUID)."]);
    }

    private static bool IsUuidRoot(string root) => UuidText.IsDLayout(root) || UuidText.IsNLayout(root);
}
