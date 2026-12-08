// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// The identity of an EHR subject: <c>EHR_STATUS.subject.external_ref.namespace</c> and
/// <c>.id.value</c>. Both parts are non-empty and compare ordinally, including trailing whitespace.
/// </summary>
public sealed record SubjectKey
{
    /// <summary>Initializes a new instance of the <see cref="SubjectKey"/> class.</summary>
    /// <exception cref="ArgumentException">A part is empty.</exception>
    /// <exception cref="ArgumentNullException">A part is null.</exception>
    public SubjectKey(string @namespace, string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(@namespace);
        ArgumentException.ThrowIfNullOrEmpty(id);
        Namespace = @namespace;
        Id = id;
    }

    /// <summary>Gets the external reference namespace.</summary>
    public string Namespace { get; }

    /// <summary>Gets the external reference id value.</summary>
    public string Id { get; }

    /// <summary>
    /// Reads the subject an EHR with <paramref name="status"/> is linked to: the subject's
    /// <c>external_ref.namespace</c> and <c>external_ref.id.value</c>. This is the only place a subject key is derived
    /// from content, so the link a store keeps and the status it stores cannot disagree.
    /// </summary>
    /// <param name="status">The EHR_STATUS.</param>
    /// <param name="subject">The key; null when the status has no subject or its subject has no external reference.</param>
    /// <returns>
    /// False when the subject has an external reference that lacks a non-empty namespace or id value: such a reference
    /// could never be found again by subject, so it is invalid rather than "no subject".
    /// </returns>
    public static bool TryFromEhrStatus(EhrStatus status, out SubjectKey? subject)
    {
        ArgumentNullException.ThrowIfNull(status);
        subject = null;
        PartyRef? externalRef = status.Subject?.ExternalRef;
        if (externalRef is null)
        {
            return true;
        }

        string? id = externalRef.Id?.Value;
        if (string.IsNullOrEmpty(externalRef.Namespace) || string.IsNullOrEmpty(id))
        {
            return false;
        }

        subject = new SubjectKey(externalRef.Namespace, id);
        return true;
    }
}
