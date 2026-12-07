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
    /// Checks the status (adding to <paramref name="errors"/>), gives it a PARTY_SELF subject when it has none, and
    /// returns the subject the EHR is linked to: the external reference's namespace and id, or null without one. An
    /// external reference must have both, since a partial one could never be found again by subject.
    /// </summary>
    public static SubjectKey? Prepare(EhrStatus status, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (string.IsNullOrEmpty(status.ArchetypeNodeId))
        {
            errors.Add("EHR_STATUS.archetype_node_id is required.");
        }

        if (string.IsNullOrEmpty(status.Name?.Value))
        {
            errors.Add("EHR_STATUS.name is required.");
        }

        status.Subject ??= new PartySelf();
        PartyRef? externalRef = status.Subject.ExternalRef;
        if (externalRef is null)
        {
            return null;
        }

        string? id = externalRef.Id?.Value;
        if (string.IsNullOrEmpty(externalRef.Namespace) || string.IsNullOrEmpty(id))
        {
            errors.Add("EHR_STATUS.subject.external_ref needs both a namespace and an id value.");
            return null;
        }

        return new SubjectKey(externalRef.Namespace, id);
    }
}