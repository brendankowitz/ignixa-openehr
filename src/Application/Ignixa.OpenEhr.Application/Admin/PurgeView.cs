// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// A successful physical delete, which the Api answers 204 either way: the target was removed now
/// (<paramref name="AlreadyPurged"/> false, with the <paramref name="Counts"/> of what was removed), or an earlier delete
/// had already removed it (true, no counts). <paramref name="DeletedAt"/> is the tombstone's time.
/// </summary>
/// <param name="AlreadyPurged">Whether an earlier delete had already removed the target.</param>
/// <param name="DeletedAt">The time of the delete that removed the target (UTC, whole milliseconds).</param>
/// <param name="Counts">The rows this delete removed; null when it was already purged.</param>
public sealed record PurgeView(bool AlreadyPurged, DateTimeOffset DeletedAt, PurgeCounts? Counts)
{
    internal static PurgeView Of(PurgeResult.Purged purged) => new(false, purged.Tombstone.DeletedAt, purged.Counts);

    internal static PurgeView Of(PurgeResult.AlreadyPurged already) => new(true, already.Tombstone.DeletedAt, null);
}
