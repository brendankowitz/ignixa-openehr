// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// The form in which a client's version uid reaches the store. The store compares version uids ordinally, but a UUID
/// object id names the same object in any case, so every version uid the Application accepts from a client is rebuilt
/// with its object id as the lower-case <c>D</c> form the server assigns. The creating system id is an opaque string and
/// stays as given (it compares case-sensitively).
/// </summary>
internal static class CanonicalVersionUid
{
    /// <summary>Rebuilds trunk version <paramref name="uid"/> of the object <paramref name="objectUid"/> it names.</summary>
    public static ObjectVersionId Of(Guid objectUid, ObjectVersionId uid) =>
        ObjectVersionId.Create(objectUid.ToString("D"), uid.CreatingSystemId, uid.TrunkVersion);
}
