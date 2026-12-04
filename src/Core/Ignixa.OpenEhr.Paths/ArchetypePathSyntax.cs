// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Paths;

/// <summary>Lexical forms of node-id predicates. Matching is ordinal and culture-invariant.</summary>
internal static partial class ArchetypePathSyntax
{
    // ADL 2 NAMESPACE (openEHR BaseLexer.g4): dot-separated labels, each a letter followed by letters, digits,
    // '_', '-' or percent-encoded octets, and then '::'.
    private const string NamespacePrefix =
        @"(?:[A-Za-z](?:[A-Za-z0-9_-]|%[0-9A-Fa-f]{2})*(?:\.[A-Za-z](?:[A-Za-z0-9_-]|%[0-9A-Fa-f]{2})*)*::)?";

    // The archetype-id form accepted by Templates FindByPath: originator-package-class.concept.vN[.N...].
    private const string ArchetypeId =
        @"[A-Za-z][A-Za-z0-9_]*-[A-Za-z0-9_]+-[A-Za-z0-9_]+\.[A-Za-z0-9_]+(?:-[A-Za-z0-9_]+)*\.v[0-9]+(?:\.[0-9]+)*";

    private const string Code = @"(?:at|id)[0-9]+(?:\.[0-9]+)*";

    /// <summary>
    /// Whether <paramref name="text"/> is an at-code or id-code (<c>at0001</c>, <c>at0001.1</c>, <c>id5</c>) or an
    /// archetype id with an optional namespace (<c>org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1</c>).
    /// </summary>
    public static bool IsNodeId(ReadOnlySpan<char> text) => NodeId().IsMatch(text);

    [GeneratedRegex("^(?:" + Code + "|" + NamespacePrefix + ArchetypeId + @")\z", RegexOptions.CultureInvariant)]
    private static partial Regex NodeId();
}
