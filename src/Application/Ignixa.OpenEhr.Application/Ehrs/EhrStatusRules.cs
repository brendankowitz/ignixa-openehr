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
    /// Creates the status of an EHR created without one: PARTY_SELF without an external reference, queryable and
    /// modifiable.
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
    /// Checks the status without changing it (adding to <paramref name="errors"/>) and returns the subject the EHR is
    /// linked to: the external reference's namespace and id, or null without one (a status without a subject is given a
    /// PARTY_SELF one when it is committed). An external reference must have both, since a partial one could never be
    /// found again by subject. Missing (null) RM-mandatory attributes are left to the RM mandatory check; this only
    /// rejects present but empty ones.
    /// </summary>
    public static SubjectKey? Check(EhrStatus status, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (status.ArchetypeNodeId is { Length: 0 })
        {
            errors.Add("EHR_STATUS.archetype_node_id must not be empty.");
        }

        if (status.Name?.Value is { Length: 0 })
        {
            errors.Add("EHR_STATUS.name must not be empty.");
        }

        SubjectKey? subject = SubjectOf(status);
        if (subject is null && status.Subject?.ExternalRef is not null)
        {
            errors.Add("EHR_STATUS.subject.external_ref needs both a namespace and an id value.");
        }

        return subject;
    }

    /// <summary>
    /// Gets the subject an EHR with this status is linked to: the subject's external reference namespace and id, or
    /// null when it has no complete external reference.
    /// </summary>
    public static SubjectKey? SubjectOf(EhrStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        PartyRef? externalRef = status.Subject?.ExternalRef;
        string? id = externalRef?.Id?.Value;
        return externalRef is null || string.IsNullOrEmpty(externalRef.Namespace) || string.IsNullOrEmpty(id)
            ? null
            : new SubjectKey(externalRef.Namespace, id);
    }
}