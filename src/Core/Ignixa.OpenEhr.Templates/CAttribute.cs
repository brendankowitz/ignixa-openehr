// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// A constraint on one RM attribute (AOM <c>C_SINGLE_ATTRIBUTE</c> or <c>C_MULTIPLE_ATTRIBUTE</c>).
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Mirrors the AOM 1.4 class C_ATTRIBUTE.")]
public sealed class CAttribute
{
    private static readonly FrozenDictionary<string, string> KnownNames = RmTypeRegistry.All
        .SelectMany(type => type.Attributes).Select(attribute => attribute.Name)
        .Concat(RmFunctionCatalog.Names).Distinct(StringComparer.Ordinal)
        .ToFrozenDictionary(name => name, StringComparer.Ordinal);

    internal CAttribute(string rmAttributeName, Interval<int> existence, Cardinality? cardinality, bool? matchNegated, IReadOnlyList<CObject> children)
    {
        RmAttributeName = rmAttributeName;
        ValidationName = KnownNames.GetValueOrDefault(rmAttributeName);
        Existence = existence;
        Cardinality = cardinality;
        MatchNegated = matchNegated;
        Children = children;
    }

    /// <summary>Gets the RM attribute name, such as <c>items</c> or <c>value</c>.</summary>
    public string RmAttributeName { get; }

    internal string? ValidationName { get; }

    /// <summary>Gets whether the attribute must be present (0..0, 0..1 or 1..1).</summary>
    public Interval<int> Existence { get; }

    /// <summary>Gets the container cardinality, or <see langword="null"/> for a single-valued attribute.</summary>
    public Cardinality? Cardinality { get; }

    /// <summary>Gets a value indicating whether this is a container (<c>C_MULTIPLE_ATTRIBUTE</c>) attribute.</summary>
    public bool IsMultiple => Cardinality is not null;

    /// <summary>Gets the optional <c>match_negated</c> flag as written, or <see langword="null"/> when absent.</summary>
    public bool? MatchNegated { get; }

    /// <summary>
    /// Gets the allowed objects, in document order. Several children are alternatives (single-valued
    /// attribute) or allowed members (container attribute).
    /// </summary>
    public IReadOnlyList<CObject> Children { get; }
}
