// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Serialization;

/// <summary>
/// Where an RM object is read: the document root (static type) or an attribute (logical and storage views).
/// Resolves an RM type name read from the document (a JSON <c>_type</c>, an XML <c>xsi:type</c>) into the logical
/// type and the storable closure. Shared by the canonical JSON and XML readers.
/// </summary>
internal readonly struct RmObjectSlot
{
    private readonly RmTypeInfo? _staticType;
    private readonly RmAttributeInfo? _logical;
    private readonly RmAttributeInfo? _storage;

    private RmObjectSlot(RmTypeInfo? staticType, RmAttributeInfo? logical, RmAttributeInfo? storage)
    {
        _staticType = staticType;
        _logical = logical;
        _storage = storage;
    }

    /// <summary>The logical RM type the value must conform to.</summary>
    public string DeclaredRmTypeName => _staticType?.RmName ?? _logical!.RmTypeName;

    public static RmObjectSlot ForRoot(RmTypeInfo staticType) => new(staticType, null, null);

    public static RmObjectSlot ForAttribute(RmAttributeInfo logical, RmAttributeInfo storage) => new(null, logical, storage);

    public bool TryResolve(string rmTypeName, out (RmTypeInfo Logical, RmTypeInfo Storage) resolution)
    {
        resolution = default;
        if (_staticType is not null)
        {
            if (!_staticType.TryResolveValueType(rmTypeName, out var root))
            {
                return false;
            }

            resolution = (root.Logical, root.Storage);
            return true;
        }

        if (!_logical!.TryResolveValueType(rmTypeName, out var logical))
        {
            return false;
        }

        // The logical view decides the RM type; the storage view, whose CLR property is the one set, decides
        // the closure to create (they differ under a widened generic, e.g. DV_INTERVAL<DV_ORDERED>.lower).
        if (ReferenceEquals(_logical, _storage))
        {
            resolution = (logical.Logical, logical.Storage);
            return true;
        }

        if (!_storage!.TryResolveValueType(logical.Logical.RmName, out var storage))
        {
            return false;
        }

        resolution = (logical.Logical, storage.Storage);
        return true;
    }
}
