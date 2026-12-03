// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Rm;

/// <summary>
/// The UID syntax shared by <see cref="ObjectVersionId"/> and <see cref="HierObjectId"/>.
/// </summary>
internal static partial class UidSyntax
{
    /// <summary>The separator between the parts of an <c>UID_BASED_ID</c> value.</summary>
    internal const string Separator = "::";

    /// <summary>
    /// Returns whether <paramref name="text"/> is a UID: a UUID, an ISO OID, or an internet-id style name. A UUID
    /// (8-4-4-4-12 hex) and an OID (<c>digits(.digits)+</c>) are both subsets of the internet-id rule, so one pattern
    /// covers all three: an alphanumeric start, then letters, digits, <c>_</c> or <c>-</c>, with non-empty
    /// dot-separated labels.
    /// </summary>
    internal static bool IsValid(string text) => UidRegex().IsMatch(text);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]*(?:\\.[A-Za-z0-9_-]+)*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex UidRegex();
}
