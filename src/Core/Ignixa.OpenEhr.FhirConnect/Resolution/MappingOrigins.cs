// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Remembers, for every mapping instance, the file and JSON Pointer it was read from, so a rule broken inside a
/// merged tree is reported in the file that contributed the mapping. Keyed by reference: mappings are records with
/// value equality, and two equal mappings from different files are different origins. The keys are weak, so the
/// intermediate trees a merge supersedes are not kept alive by their provenance.
/// </summary>
internal sealed class MappingOrigins
{
    private readonly ConditionalWeakTable<Mapping, Origin> _origins = [];

    /// <summary>Records the origin of every mapping in a document's tree.</summary>
    public void Register(SourceFile file, IReadOnlyList<Mapping> mappings) => Register(file, mappings, "/mappings");

    /// <summary>Records that <paramref name="derived"/> (a changed copy) has the origin of <paramref name="original"/>.</summary>
    public void Derive(Mapping original, Mapping derived) => _origins.AddOrUpdate(derived, Find(original));

    /// <summary>
    /// Creates a fatal issue positioned at <paramref name="key"/> of <paramref name="mapping"/> (or at the mapping itself
    /// when <paramref name="key"/> is null) in the file it came from.
    /// </summary>
    public FhirConnectIssue Fatal(Mapping mapping, string? key, string code, string message)
    {
        var origin = Find(mapping);
        return origin.File.Fatal(code, key is null ? origin.Pointer : JsonPointerText.Append(origin.Pointer, key), message);
    }

    private Origin Find(Mapping mapping) =>
        _origins.TryGetValue(mapping, out var origin)
            ? origin
            : throw new InvalidOperationException($"mapping '{mapping.Name}' has no recorded origin; every merged mapping must be derived from a registered one");

    private void Register(SourceFile file, IReadOnlyList<Mapping> mappings, string pointer)
    {
        for (var i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            var itemPointer = JsonPointerText.Append(pointer, i);
            _origins.AddOrUpdate(mapping, new Origin(file, itemPointer));
            Register(file, mapping.FollowedBy, $"{itemPointer}/followedBy/mappings");
            if (mapping.Reference is { } reference)
            {
                Register(file, reference.Mappings, $"{itemPointer}/reference/mappings");
            }
        }
    }

    private sealed record Origin(SourceFile File, string Pointer);
}
