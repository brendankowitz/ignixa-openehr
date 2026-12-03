// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Remembers, for every mapping instance, the file and JSON Pointer it was read from, so a rule broken inside a
/// merged tree is reported in the file that contributed the mapping. Keyed by reference: mappings are records
/// with value equality, and two equal mappings from different files are different origins.
/// </summary>
internal sealed class MappingOrigins
{
    private readonly Dictionary<Mapping, (SourceFile File, string Pointer)> _origins = new(ReferenceEqualityComparer.Instance);

    /// <summary>Records the origin of every mapping in a document's tree.</summary>
    public void Register(SourceFile file, IReadOnlyList<Mapping> mappings) => Register(file, mappings, "/mappings");

    /// <summary>Records that <paramref name="derived"/> (a changed copy) has the origin of <paramref name="original"/>.</summary>
    public void Derive(Mapping original, Mapping derived) => _origins[derived] = _origins[original];

    /// <summary>Creates a fatal issue positioned at <paramref name="key"/> of <paramref name="mapping"/> in the file it came from.</summary>
    public FhirConnectIssue Fatal(Mapping mapping, string key, string code, string message)
    {
        var (file, pointer) = _origins[mapping];
        return file.Fatal(code, JsonPointerText.Append(pointer, key), message);
    }

    private void Register(SourceFile file, IReadOnlyList<Mapping> mappings, string pointer)
    {
        for (var i = 0; i < mappings.Count; i++)
        {
            var mapping = mappings[i];
            var itemPointer = JsonPointerText.Append(pointer, i);
            _origins[mapping] = (file, itemPointer);
            Register(file, mapping.FollowedBy, $"{itemPointer}/followedBy/mappings");
            if (mapping.Reference is { } reference)
            {
                Register(file, reference.Mappings, $"{itemPointer}/reference/mappings");
            }
        }
    }
}
