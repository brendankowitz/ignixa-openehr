// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The context defaults of an external reference's parts (<c>ctx/id_namespace</c>, <c>ctx/id_scheme</c>, Simplified
/// Formats 6.2). They fill a reference that has an id but lacks the part; they never create a reference.
/// </summary>
/// <param name="Namespace">The default <c>OBJECT_REF.namespace</c>, or <see langword="null"/>.</param>
/// <param name="Scheme">The default <c>GENERIC_ID.scheme</c>, or <see langword="null"/>.</param>
internal sealed record SdtReferenceDefaults(string? Namespace, string? Scheme)
{
    /// <summary>Gets the defaults of a document without either context field.</summary>
    public static SdtReferenceDefaults None { get; } = new(null, null);
}
