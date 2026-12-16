// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// A version of a FHIR resource as the FHIR sync job orders it against another version of the same resource: its
/// version id and, when known, the instant it was made (an upsert's <c>meta.lastUpdated</c>, a deletion's
/// <c>lastModified</c>).
/// </summary>
/// <remarks>
/// Two versions that both have an instant are ordered by instant, then by version id (<see cref="CompareVersionIds"/>),
/// the order the sync job sorts a history window in; two that do not both have one are ordered by version id as numbers
/// when both ids are integers, and not at all otherwise.
/// </remarks>
/// <param name="VersionId">The version id (<c>meta.versionId</c>).</param>
/// <param name="LastUpdated">The instant the version was made, or null when it is not known (a <c>$commit</c>).</param>
internal sealed partial record FhirSourceVersion(string VersionId, DateTimeOffset? LastUpdated)
{
    /// <summary>
    /// Whether <paramref name="id"/> is a FHIR id: 1 to 64 of letters, digits, <c>-</c> and <c>.</c>, the grammar of a
    /// logical id and of <c>meta.versionId</c>. The one definition the sync job's walker reads ids with and a stored
    /// <c>FEEDER_AUDIT</c>'s version is read back with.
    /// </summary>
    public static bool IsId(string id) => IdPattern().IsMatch(id);

    /// <summary>
    /// Compares two version ids: as numbers when both are digits, digits before any other id, otherwise ordinally. The
    /// tie-break of the sync job's window order, for versions made at the same instant.
    /// </summary>
    public static int CompareVersionIds(string? x, string? y)
    {
        bool xIsNumber = TryParseInteger(x, out long xNumber);
        bool yIsNumber = TryParseInteger(y, out long yNumber);
        return (xIsNumber, yIsNumber) switch
        {
            (true, true) => xNumber.CompareTo(yNumber),
            (true, false) => -1,
            (false, true) => 1,
            _ => string.CompareOrdinal(x, y),
        };
    }

    /// <summary>
    /// Gets whether this version was made before <paramref name="other"/>, a version of the same resource; null when the
    /// two cannot be ordered (see the remarks). Equal versions are not older.
    /// </summary>
    public bool? IsOlderThan(FhirSourceVersion other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (LastUpdated is { } mine && other.LastUpdated is { } theirs)
        {
            return mine != theirs ? mine < theirs : CompareVersionIds(VersionId, other.VersionId) < 0;
        }

        return TryParseInteger(VersionId, out long myNumber) && TryParseInteger(other.VersionId, out long theirNumber)
            ? myNumber < theirNumber
            : null;
    }

    private static bool TryParseInteger(string? id, out long number) =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out number);

    [GeneratedRegex(@"\A[A-Za-z0-9\-.]{1,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
