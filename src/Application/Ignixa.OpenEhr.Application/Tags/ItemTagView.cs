// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// An ITEM_TAG as the requests answer it. The Api renders the RM ITEM_TAG from it: <c>target</c> as a HIER_OBJECT_ID (when
/// <paramref name="Target"/> is a versioned object uid) or an OBJECT_VERSION_ID (a version uid) in the <c>local</c>
/// namespace, typed by <paramref name="TargetKind"/> (COMPOSITION or EHR_STATUS), and <c>owner_id</c> as the EHR
/// <paramref name="OwnerId"/>.
/// </summary>
/// <param name="Key">The tag key.</param>
/// <param name="Value">The tag value, or null when it has none.</param>
/// <param name="TargetPath">The path of the tagged item inside the target, or null when the whole target is tagged.</param>
/// <param name="Target">The versioned object uid (<c>D</c> form) or the version uid text, as the target names it.</param>
/// <param name="TargetKind">The kind of the versioned object the target belongs to.</param>
/// <param name="OwnerId">The EHR that owns the target.</param>
public sealed record ItemTagView(
    string Key, string? Value, string? TargetPath, string Target, VersionedObjectKind TargetKind, Guid OwnerId)
{
    internal static ItemTagView From(ItemTagRecord record) =>
        new(
            record.Tag.Key,
            record.Tag.Value,
            record.Tag.TargetPath,
            record.Target.VersionUid ?? record.Target.VersionedObjectUid.ToString("D"),
            record.Target.Kind,
            record.EhrId);
}
