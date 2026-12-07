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
    private readonly Queue<(object Source, object Target, RmTypeInfo SourceType, RmTypeInfo StorageType, string Path)> _pending = new();

    public BuildIssue? Issue { get; private set; }

    public bool TryCopy(object? source, string path, out object? result)
    {
        result = CopyValue(source, path);
        while (Issue is null && _pending.TryDequeue(out var work))
        {
            foreach (var sourceAttribute in work.SourceType.Attributes)
            {
                var attribute = work.StorageType == work.SourceType ? sourceAttribute : work.StorageType.FindAttribute(sourceAttribute.Name)!;
                var value = sourceAttribute.Get(work.Source);
                var memberPath = CompositionBuilder.Join(work.Path, attribute.Name);
                if (value is not null && attribute.ClrType == typeof(object) && !FitsObjectSlot(sourceAttribute, value))
                {
                    Issue = new BuildIssue(memberPath, $"Supply a value of the logical RM type '{sourceAttribute.RmTypeName}'.");
                    break;
                }

                var copy = attribute.IsContainer ? CopyContainer(value, attribute, memberPath) : CopyValue(value, memberPath);
                if (Issue is not null)
                {
                    break;
                }

                attribute.Set(work.Target, copy);
            }
        }

        return Issue is null;
    }

    private static bool FitsObjectSlot(RmAttributeInfo attribute, object value) => attribute.RmTypeName switch
    {
        "Real" => value is double,
        "Any" when value is string or bool or char or byte or int or long or double => true,
        _ => RmTypeRegistry.TryGetByClrType(value.GetType(), out var type)
            && (attribute.RmTypeName == "Any" || attribute.TryResolveValueType(type.RmName, out _)),
    };

    private object? CopyValue(object? source, string path)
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
            Unsupported(path);
            return null;
        }

        // Use the closure proved by the shape walk, never one inferred from the caller's generic container.
        var storage = storageTypes?.GetValueOrDefault(source) ?? type;
        var target = storage.Create();
        _copies.Add(source, target);
        _pending.Enqueue((source, target, type, storage, path));
        return target;
    }

    private object? CopyContainer(object? value, RmAttributeInfo attribute, string path)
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
                    dictionary.Add(entry.Key, CopyValue(entry.Value, path));
                }

                return dictionary;
            case IList source:
                var list = (IList)Activator.CreateInstance(attribute.ClrType)!;
                for (var i = 0; i < source.Count; i++)
                {
                    list.Add(CopyValue(source[i], FormattableString.Invariant($"{path}[{i + 1}]")));
                }

                return list;
            default:
                Unsupported(path);
                return null;
        }

    }

    private void Unsupported(string path) =>
        Issue ??= new BuildIssue(path, "Use registered RM values and their standard collections; unsupported objects cannot be copied.");
}
