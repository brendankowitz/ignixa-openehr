// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Where a refused write target lies, as an immutable value handed from a receiver to the next step. The default value
/// is unproven.
/// </summary>
/// <param name="Kind">What is proven about the position.</param>
/// <param name="DefinitionPath">
/// The <see cref="R4Schema"/> definition of the position's children; null when it has none or is not known.
/// </param>
internal readonly record struct TargetProvenance(TargetProvenanceKind Kind, string? DefinitionPath)
{
    /// <summary>Returns the provenance of the element <paramref name="name"/> below this position.</summary>
    public TargetProvenance Step(string name)
    {
        // An empty name names no element. The published parser leaves the escapes of a delimited identifier undecoded,
        // so a name with a backslash is a spelling of some other name, and comparing it with element names proves nothing.
        if (name.Length == 0 || name.Contains('\\', StringComparison.Ordinal)
            || Kind == TargetProvenanceKind.Unproven || (Kind == TargetProvenanceKind.Resource && name == "meta"))
        {
            return default;
        }

        var element = DefinitionPath is null ? null : R4Schema.Element(DefinitionPath, name);
        return element switch
        {
            // An unknown element name is not Meta either. At a root, though, FHIRPath reads a leading type name as the
            // resource itself, and only type names start with a capital.
            null => Kind == TargetProvenanceKind.Ordinary || char.IsAsciiLetterLower(name[0]) ? new(TargetProvenanceKind.Ordinary, null) : default,
            { HoldsResources: true } => default,
            { IsChoice: false, Types: [var type] } when !R4Schema.IsPrimitive(type) =>
                new(TargetProvenanceKind.Ordinary, R4Schema.ChildDefinitionPath(DefinitionPath!, element, type)),
            _ => new(TargetProvenanceKind.Ordinary, null),
        };
    }
}
