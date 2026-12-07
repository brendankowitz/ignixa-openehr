// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The BASE 1.2.0 lexical forms of the identifier types, the single source <see cref="RmValidator.Validate"/> uses, and the
/// UID rule <see cref="ObjectVersionId"/> and <see cref="HierObjectId"/> parse with. ASCII only, anchored with <c>\z</c> so a
/// trailing newline is rejected.
/// </summary>
internal static partial class IdentifierSyntax
{
    /// <summary>The separator between the parts of an <c>UID_BASED_ID</c> value.</summary>
    internal const string Separator = "::";

    // One label of a reverse domain name (RFC 1034/1123): alphanumeric at both ends, hyphens inside. Underscores are also
    // tolerated inside, as real system ids use them (the CNF fixtures' EMR_APP).
    private const string DomainLabel = "[A-Za-z0-9](?:[A-Za-z0-9_-]*[A-Za-z0-9])?";

    // A reverse domain name, e.g. org.openehr or org.example-health.
    private const string ReverseDomain = DomainLabel + "(?:\\." + DomainLabel + ")*";

    // [namespace::]publisher-package-class.concept{-specialisation}.vN[.minor.patch][-qualifier[.N]]
    // e.g. openEHR-EHR-OBSERVATION.blood_pressure.v2, openEHR-EHR-OBSERVATION.lab_test-blood_glucose.v1,
    // org.example-health::openEHR-EHR-OBSERVATION.blood_pressure.v1.1.0-rc.1 (ADL 1.4 and ADL 2 forms); the namespace
    // is a reverse domain name.
    private const string ArchetypeIdPattern =
        "^(?:" + ReverseDomain + "::)?"
        + "[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*"
        + "\\.[A-Za-z0-9_]+(?:-[A-Za-z0-9_]+)*"
        + "\\.v[0-9]+(?:\\.[0-9]+\\.[0-9]+)?(?:-[A-Za-z]+(?:\\.[0-9]+)?)?\\z";

    /// <summary>
    /// Whether <paramref name="text"/> is a UID: a UUID, an ISO OID or an INTERNET_ID. A UUID (8-4-4-4-12 hex) and an OID
    /// (<c>digits(.digits)+</c>) are both reverse domain names under <see cref="IsInternetId"/>, which therefore decides.
    /// </summary>
    internal static bool IsUid(string text) => IsInternetId(text);

    /// <summary>
    /// Whether <paramref name="text"/> is an INTERNET_ID: dot-separated labels that start and end with a letter or digit, with
    /// hyphens (and underscores) inside.
    /// </summary>
    internal static bool IsInternetId(string text) => InternetIdRegex().IsMatch(text);

    /// <summary>Whether <paramref name="text"/> is a UUID in the 8-4-4-4-12 hexadecimal form (either case).</summary>
    internal static bool IsUuid(string text) => UuidRegex().IsMatch(text);

    /// <summary>Whether <paramref name="text"/> is an ISO OID: at least two dot-separated runs of digits.</summary>
    internal static bool IsIsoOid(string text) => IsoOidRegex().IsMatch(text);

    /// <summary>
    /// Whether <paramref name="text"/> is a BASE <c>VERSION_TREE_ID</c>: <c>trunk</c> or <c>trunk.branch.version</c>, each a
    /// run of ASCII digits whose value is at least 1 (numbering starts at 1). This is the lexical rule only: leading zeros and
    /// values beyond <see cref="int"/> are allowed, unlike the canonical form <see cref="ObjectVersionId.Parse"/> requires.
    /// </summary>
    internal static bool IsVersionTreeId(string text) =>
        VersionTreeIdRegex().IsMatch(text) && text.Split('.').All(component => component.Any(digit => digit != '0'));

    /// <summary>
    /// Whether <paramref name="text"/> is a BASE <c>OBJECT_VERSION_ID</c>: <c>object_id::creating_system_id::version_tree_id</c>,
    /// two UIDs and a lexical <see cref="IsVersionTreeId">VERSION_TREE_ID</see>. A UID never contains <c>:</c>, so the value
    /// splits unambiguously.
    /// </summary>
    internal static bool IsObjectVersionId(string text) =>
        text.Split(Separator) is [var objectId, var creatingSystemId, var versionTreeId]
        && IsUid(objectId)
        && IsUid(creatingSystemId)
        && IsVersionTreeId(versionTreeId);

    /// <summary>
    /// Whether <paramref name="text"/> is a BASE <c>HIER_OBJECT_ID</c>: a UID root, then optionally <c>::</c> and a non-empty
    /// extension (everything after the first <c>::</c>, which may itself contain <c>::</c>).
    /// </summary>
    internal static bool IsHierObjectId(string text)
    {
        int separator = text.IndexOf(Separator, StringComparison.Ordinal);
        return separator < 0
            ? IsUid(text)
            : IsUid(text[..separator]) && separator + Separator.Length < text.Length;
    }

    /// <summary>Whether <paramref name="text"/> is an openEHR archetype id; see <see cref="ArchetypeIdPattern"/>.</summary>
    internal static bool IsArchetypeId(string text) => ArchetypeIdRegex().IsMatch(text);

    [GeneratedRegex("^" + ReverseDomain + "\\z", RegexOptions.CultureInvariant)]
    private static partial Regex InternetIdRegex();

    [GeneratedRegex("^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex UuidRegex();

    [GeneratedRegex("^[0-9]+(?:\\.[0-9]+)+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex IsoOidRegex();

    [GeneratedRegex("^[0-9]+(?:\\.[0-9]+\\.[0-9]+)?\\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionTreeIdRegex();

    [GeneratedRegex(ArchetypeIdPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ArchetypeIdRegex();
}
