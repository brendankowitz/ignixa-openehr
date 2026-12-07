// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The committer's <c>external_ref</c> (a PARTY_REF) sent in the <c>openehr-audit-details</c> header. Each part must be
/// non-empty printable ASCII because it travels in an HTTP header.
/// </summary>
public sealed class OpenEhrCommitterReference
{
    /// <exception cref="ArgumentException">A part is empty or contains a character outside printable ASCII.</exception>
    public OpenEhrCommitterReference(string id, string idNamespace, string type)
    {
        Id = Checked(id, nameof(id));
        Namespace = Checked(idNamespace, nameof(idNamespace));
        Type = Checked(type, nameof(type));
    }

    public string Id { get; }

    public string Namespace { get; }

    public string Type { get; }

    private static string Checked(string value, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        return HeaderText.IsPrintable(value)
            ? value
            : throw new ArgumentException("The value must be non-empty printable ASCII.", parameterName);
    }
}
