// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Copies caller-owned graphs using registry attributes rather than reflecting over RM properties.</summary>
internal sealed class RmInputCopy(IReadOnlyDictionary<object, RmTypeInfo>? storageTypes)
{
    private readonly Dictionary<object, object> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<(object Source, object Target, RmTypeInfo SourceType, RmTypeInfo StorageType)> _pending = new();
    private bool _unsupported;

    public bool TryCopy(object? source, out object? result)
    {
        result = CopyValue(source);
        while (!_unsupported && _pending.TryDequeue(out var work))
        {
            foreach (var sourceAttribute in work.SourceType.Attributes)
            {
                var attribute = work.StorageType == work.SourceType ? sourceAttribute : work.StorageType.FindAttribute(sourceAttribute.Name)!;
                var value = sourceAttribute.Get(work.Source);
                var copy = attribute.IsContainer ? CopyContainer(value, attribute) : CopyValue(value);
                if (_unsupported)
                {
                    break;
                }

                attribute.Set(work.Target, copy);
            }
        }

        return !_unsupported;
    }

    private object? CopyValue(object? source)
    {
        if (source is null or string || source.GetType().IsValueType)
        {
            return source;
        }

        if (_copies.TryGetValue(source, out var existing))
        {
            return existing;
        }

        if (!RmTypeRegistry.TryGetByClrType(source.GetType(), out var type))
        {
            _unsupported = true;
            return null;
        }

        // Use the closure proved by the shape walk, never one inferred from the caller's generic container.
        var storage = storageTypes?.GetValueOrDefault(source) ?? type;
        var target = storage.Create();
        _copies.Add(source, target);
        _pending.Enqueue((source, target, type, storage));
        return target;
    }

    private object? CopyContainer(object? value, RmAttributeInfo attribute)
    {
        switch (value)
        {
            case null:
                return null;
            case byte[] bytes:
                return bytes.Clone();
            case IDictionary source:
                var dictionary = (IDictionary)Activator.CreateInstance(attribute.ClrType)!;
                foreach (DictionaryEntry entry in source)
                {
                    dictionary.Add(entry.Key, CopyValue(entry.Value));
                }

                return dictionary;
            case IList source:
                var list = (IList)Activator.CreateInstance(attribute.ClrType)!;
                foreach (var item in source)
                {
                    list.Add(CopyValue(item));
                }

                return list;
            default:
                _unsupported = true;
                return null;
        }
    }
}
