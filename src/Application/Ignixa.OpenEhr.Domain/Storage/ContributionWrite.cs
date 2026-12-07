// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>
/// A contribution to commit atomically: one or more versions, each of a different versioned object. An EHR_STATUS
/// is created only together with its EHR, so a <see cref="NewEhr"/> write carries exactly one EHR_STATUS create
/// (for the same EHR id) and a write without it carries none. The shape is validated on construction.
/// </summary>
public sealed record ContributionWrite
{
    /// <summary>Initializes a new instance of the <see cref="ContributionWrite"/> class.</summary>
    /// <exception cref="ArgumentException">The versions are empty or repeat a versioned object, or the new-EHR rules are broken.</exception>
    public ContributionWrite(
        Guid uid,
        Guid ehrId,
        AuditDetails audit,
        DateTimeOffset timeCommitted,
        IReadOnlyList<VersionWrite> versions,
        NewEhrWrite? newEhr = null)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(versions);
        if (versions.Count == 0)
        {
            throw new ArgumentException("A contribution needs at least one version.", nameof(versions));
        }

        if (versions.Select(v => v.VersionedObjectUid).Distinct().Count() != versions.Count)
        {
            throw new ArgumentException("A contribution can hold only one version per versioned object.", nameof(versions));
        }

        ValidateNewEhr(ehrId, versions, newEhr);

        Uid = uid;
        EhrId = ehrId;
        Audit = audit;
        TimeCommitted = timeCommitted;
        Versions = versions.ToArray();
        NewEhr = newEhr;
    }

    /// <summary>Gets the contribution uid.</summary>
    public Guid Uid { get; }

    /// <summary>Gets the EHR the contribution is committed to.</summary>
    public Guid EhrId { get; }

    /// <summary>Gets the contribution audit.</summary>
    public AuditDetails Audit { get; }

    /// <summary>Gets when the contribution is committed.</summary>
    public DateTimeOffset TimeCommitted { get; }

    /// <summary>Gets the versions, in commit order.</summary>
    public IReadOnlyList<VersionWrite> Versions { get; }

    /// <summary>Gets the EHR to create with this contribution, or null for an existing EHR.</summary>
    public NewEhrWrite? NewEhr { get; }

    private static void ValidateNewEhr(Guid ehrId, IReadOnlyList<VersionWrite> versions, NewEhrWrite? newEhr)
    {
        if (newEhr is not null && newEhr.EhrId != ehrId)
        {
            throw new ArgumentException("The new EHR must have the contribution's EHR id.", nameof(newEhr));
        }

        int statusCreates = versions.Count(
            v => v.Kind == VersionedObjectKind.EhrStatus && v.Operation == VersionOperation.Create);
        int expected = newEhr is null ? 0 : 1;
        if (statusCreates != expected)
        {
            throw new ArgumentException(
                "An EHR_STATUS is created exactly once, together with its EHR: a new EHR needs one EHR_STATUS create and an existing EHR none.",
                nameof(versions));
        }
    }
}
