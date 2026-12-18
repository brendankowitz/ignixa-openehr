// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Values;

/// <summary>
/// The context defaults of an external reference's parts (<c>ctx/id_namespace</c>, <c>ctx/id_scheme</c>, Simplified
/// Formats 6.2). They fill a reference that has an id but lacks the part; they never create a reference. A reference
/// that fills a part takes it (<see cref="TakeNamespace"/>, <see cref="TakeScheme"/>), so once every reference of the
/// operation is read, <see cref="Untaken"/> names the supplied parts none took (<c>context-unused</c>). Call-local and
/// not thread-safe; <see cref="None"/> is shared but has no part to take, so it never changes.
/// </summary>
internal sealed class SdtReferenceDefaults
{
    private readonly int? _namespaceOrdinal;
    private readonly int? _schemeOrdinal;
    private bool _namespaceTaken;
    private bool _schemeTaken;

    /// <summary>Creates the defaults of an operation.</summary>
    /// <param name="namespace">The default <c>OBJECT_REF.namespace</c>, or <see langword="null"/>.</param>
    /// <param name="scheme">The default <c>GENERIC_ID.scheme</c>, or <see langword="null"/>.</param>
    /// <param name="namespaceOrdinal">The property visit that supplied <paramref name="namespace"/>.</param>
    /// <param name="schemeOrdinal">The property visit that supplied <paramref name="scheme"/>.</param>
    public SdtReferenceDefaults(string? @namespace, string? scheme, int? namespaceOrdinal = null, int? schemeOrdinal = null)
    {
        Namespace = @namespace;
        Scheme = scheme;
        _namespaceOrdinal = namespaceOrdinal;
        _schemeOrdinal = schemeOrdinal;
    }

    /// <summary>Gets the defaults of a document without either context field.</summary>
    public static SdtReferenceDefaults None { get; } = new(null, null);

    /// <summary>Gets the default <c>OBJECT_REF.namespace</c>, or <see langword="null"/>.</summary>
    public string? Namespace { get; }

    /// <summary>Gets the default <c>GENERIC_ID.scheme</c>, or <see langword="null"/>.</summary>
    public string? Scheme { get; }

    /// <summary>Returns <see cref="Namespace"/> for a reference that lacks its own, recording that a reference took it.</summary>
    public string? TakeNamespace()
    {
        if (Namespace is not null)
        {
            _namespaceTaken = true;
        }

        return Namespace;
    }

    /// <summary>Returns <see cref="Scheme"/> for an id that lacks its own, recording that a reference took it.</summary>
    public string? TakeScheme()
    {
        if (Scheme is not null)
        {
            _schemeTaken = true;
        }

        return Scheme;
    }

    /// <summary>Returns the property visits of the supplied parts no reference has taken so far, ascending.</summary>
    public IEnumerable<int> Untaken()
    {
        int?[] untaken = [_namespaceTaken ? null : _namespaceOrdinal, _schemeTaken ? null : _schemeOrdinal];
        return untaken.OfType<int>().Order();
    }
}