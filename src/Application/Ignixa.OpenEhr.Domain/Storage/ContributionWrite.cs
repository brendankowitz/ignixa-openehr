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
    /// <param name="uid">The contribution uid; unique within the tenant (a reused one is <see cref="CommitResult.ContributionAlreadyExists"/>).</param>
    /// <param name="ehrId">The EHR the contribution is committed to.</param>
    /// <param name="audit">The contribution audit.</param>
    /// <param name="timeCommitted">When the contribution is committed.</param>
    /// <param name="versions">The versions, in commit order.</param>
    /// <param name="newEhr">The EHR to create with this contribution, or null for an existing EHR.</param>
    /// <param name="requiresModifiableEhr">
    /// Whether the existing EHR must be modifiable (see <see cref="RequiresModifiableEhr"/>); not allowed with a new EHR.
    /// </param>
    /// <exception cref="ArgumentException">The versions are empty or repeat a versioned object, or the new-EHR rules are broken.</exception>
    public ContributionWrite(
        Guid uid,
        Guid ehrId,
        AuditDetails audit,
        DateTimeOffset timeCommitted,
        IReadOnlyList<VersionWrite> versions,
        NewEhrWrite? newEhr = null,
        bool requiresModifiableEhr = false)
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
        if (requiresModifiableEhr && newEhr is not null)
        {
            throw new ArgumentException(
                "A new EHR has no EHR_STATUS before the contribution, so it cannot be required to be modifiable.",
                nameof(requiresModifiableEhr));
        }

        Uid = uid;
        EhrId = ehrId;
        Audit = audit;
        TimeCommitted = timeCommitted;
        Versions = versions.ToArray();
        NewEhr = newEhr;
        RequiresModifiableEhr = requiresModifiableEhr;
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

    /// <summary>
    /// Gets a value indicating whether the EHR must be modifiable for the contribution to apply: the EHR's latest
    /// EHR_STATUS before this contribution must have <c>is_modifiable</c> true, else the commit returns
    /// <see cref="CommitResult.EhrNotModifiable"/> and applies nothing. A writer sets it when the contribution writes
    /// anything other than the EHR_STATUS (a COMPOSITION version), since <c>is_modifiable</c> governs everything in
    /// the EHR but its status; the store checks it in the same lock or transaction that applies the contribution, so a
    /// concurrent status change cannot slip in between the check and the write. An EHR_STATUS version in the same
    /// contribution does not count: the status before the contribution decides.
    /// </summary>
    public bool RequiresModifiableEhr { get; }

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
