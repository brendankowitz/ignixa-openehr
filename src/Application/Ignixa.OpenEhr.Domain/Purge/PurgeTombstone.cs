// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// The record a physical delete leaves (ADR 2613, decision 3), and the M1 audit record of the delete: the tenant, the
/// deleted target, the time, the actor and the reason code, plus the keyed digests of the source resources and source
/// versions the deleted data came from (see <see cref="IPhysicalDelete"/> for which), so a later re-ingest of one can be
/// recognised and refused. It holds no clinical content and no raw source identifier. Two tombstones are equal when every
/// part is, their digests as sets.
/// </summary>
public sealed record PurgeTombstone
{
    /// <summary>Initializes a new instance of the <see cref="PurgeTombstone"/> class.</summary>
    /// <param name="tenantId">The tenant the data was deleted from.</param>
    /// <param name="target">The deleted EHR or composition.</param>
    /// <param name="deletedAt">The time of the delete, in UTC (offset zero) and whole milliseconds (<see cref="DeletionTimeOf"/>).</param>
    /// <param name="audit">The actor and the reason.</param>
    /// <param name="sourceKeys">The resource digests of the erased source resources; kept as an immutable copy, distinct and ordered (ordinal) by key id then HMAC.</param>
    /// <param name="sourceVersionKeys">The version digests of the erased source versions (none when null); kept like <paramref name="sourceKeys"/>.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="tenantId"/> is the default value, or <paramref name="deletedAt"/> is not UTC or not whole milliseconds.
    /// </exception>
    /// <exception cref="ArgumentNullException">A part, or a digest, is null.</exception>
    public PurgeTombstone(
        TenantId tenantId,
        PurgeTarget target,
        DateTimeOffset deletedAt,
        PurgeAudit audit,
        IReadOnlyList<SourceKeyDigest> sourceKeys,
        IReadOnlyList<SourceKeyDigest>? sourceVersionKeys = null)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(sourceKeys);
        if (deletedAt.Offset != TimeSpan.Zero || deletedAt.UtcTicks % TimeSpan.TicksPerMillisecond != 0)
        {
            throw new ArgumentException("The deletion time must be UTC and whole milliseconds.", nameof(deletedAt));
        }

        TenantId = tenantId;
        Target = target;
        DeletedAt = deletedAt;
        Audit = audit;
        SourceKeys = Canonical(sourceKeys, nameof(sourceKeys));
        SourceVersionKeys = Canonical(sourceVersionKeys ?? [], nameof(sourceVersionKeys));
    }

    /// <summary>Gets the tenant the data was deleted from.</summary>
    public TenantId TenantId { get; }

    /// <summary>Gets the deleted EHR or composition.</summary>
    public PurgeTarget Target { get; }

    /// <summary>Gets the time of the delete: UTC, whole milliseconds.</summary>
    public DateTimeOffset DeletedAt { get; }

    /// <summary>Gets the actor and the reason.</summary>
    public PurgeAudit Audit { get; }

    /// <summary>Gets the resource digests of the erased source resources: distinct, ordered by key id then HMAC.</summary>
    public IReadOnlyList<SourceKeyDigest> SourceKeys { get; }

    /// <summary>Gets the version digests of the erased source versions: distinct, ordered by key id then HMAC.</summary>
    public IReadOnlyList<SourceKeyDigest> SourceVersionKeys { get; }

    /// <summary>
    /// Returns the deletion time a store stamps for <paramref name="now"/>: the same instant in UTC, truncated to the
    /// millisecond, so every store keeps (and reads back) the same value.
    /// </summary>
    public static DateTimeOffset DeletionTimeOf(DateTimeOffset now) =>
        new(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    /// <inheritdoc />
    public bool Equals(PurgeTombstone? other) =>
        other is not null
        && TenantId == other.TenantId
        && Target == other.Target
        && DeletedAt == other.DeletedAt
        && Audit == other.Audit
        && SourceKeys.SequenceEqual(other.SourceKeys)
        && SourceVersionKeys.SequenceEqual(other.SourceVersionKeys);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(TenantId, Target, DeletedAt, Audit, SourceKeys.Count, SourceVersionKeys.Count);

    private static ImmutableArray<SourceKeyDigest> Canonical(IReadOnlyList<SourceKeyDigest> digests, string parameterName)
    {
        SourceKeyDigest[] copy = [.. digests];
        if (copy.Any(digest => digest is null))
        {
            throw new ArgumentNullException(parameterName, "A source key digest must not be null.");
        }

        return
        [
            .. copy
                .Distinct()
                .OrderBy(digest => digest.KeyId, StringComparer.Ordinal)
                .ThenBy(digest => digest.Hmac, StringComparer.Ordinal),
        ];
    }
}
