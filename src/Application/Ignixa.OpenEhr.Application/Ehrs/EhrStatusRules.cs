// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>What the application requires of an EHR_STATUS before it is committed, and the default status.</summary>
internal static class EhrStatusRules
{
    /// <summary>
    /// The error for a supplied EHR_STATUS without a <c>subject</c>, which the RM makes mandatory (1..1). It names only the
    /// attribute, never a value. A request without a status is different: the EHR then gets <see cref="CreateDefault"/>.
    /// </summary>
    public const string SubjectMissing = "EHR_STATUS.subject is mandatory.";

    /// <summary>
    /// Creates the status of an EHR created without one: PARTY_SELF without an external reference, queryable and
    /// modifiable. This default is the only place a subject is supplied for the caller; a status the caller does supply
    /// must carry its own subject (<see cref="SubjectMissing"/>).
    /// </summary>
    public static EhrStatus CreateDefault() =>
        new()
        {
            ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
            Name = new DvText { Value = "EHR Status" },
            Subject = new PartySelf(),
            IsQueryable = true,
            IsModifiable = true,
        };

    /// <summary>
    /// Checks the status without changing it (adding to <paramref name="errors"/>). An external reference must have both
    /// a namespace and an id value, since a partial one could never be found again by subject (the storage port rejects
    /// it too, see <see cref="SubjectKey.TryFromEhrStatus"/>). The subject the EHR is linked to is not returned: the store
    /// reads it from the committed copy of the status. A missing subject is a request error, reported by the caller
    /// before this check (<see cref="SubjectMissing"/>); other RM rules (a blank archetype_node_id or name) are left to
    /// the RM validation of the committed copy.
    /// </summary>
    public static void Check(EhrStatus status, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (!SubjectKey.TryFromEhrStatus(status, out _))
        {
            errors.Add("EHR_STATUS.subject.external_ref needs both a namespace and an id value.");
        }
    }

    /// <summary>
    /// Gets the subject an EHR with this status is linked to: the subject's external reference namespace and id, or
    /// null when it has no complete external reference.
    /// </summary>
    public static SubjectKey? SubjectOf(EhrStatus status) =>
        SubjectKey.TryFromEhrStatus(status, out SubjectKey? subject) ? subject : null;
}