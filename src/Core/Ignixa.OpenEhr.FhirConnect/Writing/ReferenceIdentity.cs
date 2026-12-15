// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// What a fullUrl or an absolute reference names, shared by the Bundle writer's reference integrity and the FHIR source
/// reader, so both directions agree on what a fullUrl means: its <see cref="UriIdentity"/> canonical form without a
/// terminal version, a <c>urn:uuid</c> GUID in its canonical lower case.
/// </summary>
internal static class ReferenceIdentity
{
    private const string History = "/_history/";

    /// <summary>Returns the version-independent canonical identity <paramref name="text"/> names, used only to compare identities.</summary>
    public static string Key(string text) => Key(text, out _);

    /// <summary>
    /// Returns the version-independent canonical identity <paramref name="text"/> names, and the version its history
    /// suffix names in the canonical spelling (so an escaped <c>%5Fhistory</c> suffix keeps its version); null when none.
    /// </summary>
    public static string Key(string text, out string? version)
    {
        // Remove the version before folding: a GUID followed by a history suffix is not a GUID.
        const string Uuid = "urn:uuid:";
        var versionless = WithoutHistory(UriIdentity.Canonical(text), out version);
        if (versionless.StartsWith(Uuid, StringComparison.Ordinal) && Guid.TryParseExact(versionless.AsSpan(Uuid.Length), "D", out var guid))
        {
            return Uuid + guid.ToString("D");
        }

        return versionless;
    }

    /// <summary>
    /// Returns <paramref name="text"/> without a terminal history suffix (<c>…/_history/2</c>). Only a final path segment
    /// is a version, never a base segment or text in a query or fragment; the spelling is otherwise kept.
    /// </summary>
    public static string WithoutHistory(string text) => WithoutHistory(text, out _);

    /// <summary>Returns <paramref name="text"/> without a terminal history suffix, and the version it named (null when none).</summary>
    public static string WithoutHistory(string text, out string? version)
    {
        var end = text.IndexOfAny(['?', '#']);
        var path = text.AsSpan(0, end < 0 ? text.Length : end);
        var at = path.LastIndexOf(History, StringComparison.Ordinal);
        if (at >= 0 && path[(at + History.Length)..] is { IsEmpty: false } suffix && !suffix.Contains('/'))
        {
            version = suffix.ToString();
            return text.Remove(at, path.Length - at);
        }

        version = null;
        return text;
    }
}
