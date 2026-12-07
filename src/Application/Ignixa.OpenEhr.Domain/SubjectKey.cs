// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain;

/// <summary>
/// The identity of an EHR subject: <c>EHR_STATUS.subject.external_ref.namespace</c> and
/// <c>.id.value</c>. Both parts are non-empty and compare ordinally.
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
}
