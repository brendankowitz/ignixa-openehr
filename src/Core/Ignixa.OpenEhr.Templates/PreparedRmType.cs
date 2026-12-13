// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

internal sealed class PreparedRmType
{
    private static readonly ConditionalWeakTable<string, PreparedRmType> Prepared = new();

    private static readonly FrozenDictionary<string, FrozenSet<RmTypeInfo>> Candidates = RmTypeRegistry.All
        .SelectMany(type => type.Ancestors.Prepend(type.RmName).Select(name => (Name: GenericName(name), Type: type)))
        .GroupBy(entry => entry.Name, StringComparer.Ordinal)
        .ToFrozenDictionary(group => group.Key, group => group.Select(entry => entry.Type).ToFrozenSet(), StringComparer.Ordinal);

    private readonly FrozenSet<RmTypeInfo>? _accepted;
    private readonly bool _any;

    public static PreparedRmType For(string name) => Prepared.GetValue(name, static value => new PreparedRmType(value));

    private PreparedRmType(string name)
    {
        ScalarName = name.Length <= "ISO8601_DATE_TIME".Length ? name.ToUpperInvariant() : "";
        var normalized = name.Any(char.IsWhiteSpace) ? string.Concat(name.Where(character => !char.IsWhiteSpace(character))) : name;
        Registered = RmTypeRegistry.TryGet(normalized, out var registered) ? registered : null;
        _any = normalized == "Any";
        var genericName = GenericName(normalized);
        if (Candidates.TryGetValue(genericName, out var candidates))
        {
            _accepted = normalized == genericName
                ? candidates
                : candidates.Where(type => RmTypeConformance.ConformsTo(type, normalized)).ToFrozenSet();
        }
    }

    public string ScalarName { get; }

    public RmTypeInfo? Registered { get; }

    public bool Accepts(RmTypeInfo type) => _any || _accepted?.Contains(type) == true;

    private static string GenericName(string name)
    {
        var start = name.IndexOf('<', StringComparison.Ordinal);
        return start < 0 ? name : name[..start];
    }
}
