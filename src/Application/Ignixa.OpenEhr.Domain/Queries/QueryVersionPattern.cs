// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Domain.Queries;

/// <summary>
/// What a caller says about the version of a stored query: nothing (<c>""</c>), a major prefix (<c>M</c>), a minor prefix
/// (<c>M.m</c>) or a whole version (<c>M.m.p</c>, an <see cref="IsExact"/> pattern). A pattern selects the versions whose
/// leading parts equal its parts, compared as numbers, so <c>1</c> selects <c>1.2.3</c> but not <c>10.0.0</c>; the
/// highest selected version is the one a read answers (ITS-REST: a partial version selects the latest matching).
/// </summary>
/// <remarks>
/// The parts follow <see cref="QueryVersion"/>'s text rules. <c>default(QueryVersionPattern)</c> is <see cref="Any"/>, a
/// valid value, so the struct has no unset state to guard against; the parts are nested (a minor implies a major), which
/// only the factories can build.
/// </remarks>
public readonly record struct QueryVersionPattern
{
    private QueryVersionPattern(int? major, int? minor, int? patch)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
    }

    /// <summary>Gets the pattern that selects every version.</summary>
    public static QueryVersionPattern Any => default;

    /// <summary>Gets the major part, or null for <see cref="Any"/>.</summary>
    public int? Major { get; }

    /// <summary>Gets the minor part, or null when the pattern stops at the major part or is <see cref="Any"/>.</summary>
    public int? Minor { get; }

    /// <summary>Gets the patch part, or null unless the pattern is <see cref="IsExact"/>.</summary>
    public int? Patch { get; }

    /// <summary>Gets a value indicating whether the pattern names one version (all three parts).</summary>
    public bool IsExact => Patch is not null;

    /// <summary>Gets the version an exact pattern names, or null for a partial pattern.</summary>
    public QueryVersion? ExactVersion => Patch is { } patch ? new QueryVersion(Major!.Value, Minor!.Value, patch) : null;

    /// <summary>Gets the exact pattern for <paramref name="version"/>.</summary>
    public static QueryVersionPattern Exact(QueryVersion version) => new(version.Major, version.Minor, version.Patch);

    /// <summary>
    /// Parses <paramref name="text"/>: null or empty is <see cref="Any"/>; otherwise one to three numeric parts
    /// separated by dots.
    /// </summary>
    /// <returns>True, with the pattern, when the text is valid; otherwise false and <see cref="Any"/>.</returns>
    public static bool TryParse(string? text, out QueryVersionPattern pattern)
    {
        pattern = Any;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        string[] parts = text.Split('.');
        if (parts.Length > 3)
        {
            return false;
        }

        int?[] numbers = new int?[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!QueryVersion.TryParsePart(parts[i], out int number))
            {
                return false;
            }

            numbers[i] = number;
        }

        pattern = new QueryVersionPattern(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    /// <summary>Parses <paramref name="text"/> as <see cref="TryParse"/> does.</summary>
    /// <exception cref="FormatException"><paramref name="text"/> is not a valid pattern.</exception>
    public static QueryVersionPattern Parse(string? text) =>
        TryParse(text, out QueryVersionPattern pattern)
            ? pattern
            : throw new FormatException("The query version pattern is not valid.");

    /// <summary>Returns whether <paramref name="version"/> starts with this pattern's parts.</summary>
    public bool Matches(QueryVersion version) =>
        (Major is not { } major || version.Major == major)
        && (Minor is not { } minor || version.Minor == minor)
        && (Patch is not { } patch || version.Patch == patch);

    /// <summary>
    /// Gets the first version the pattern can select: its parts completed with zeros, and <c>1.0.0</c> for
    /// <see cref="Any"/>. It is the version a new query takes when none matches the pattern yet.
    /// </summary>
    public QueryVersion FirstVersion() => new(Major ?? 1, Minor ?? 0, Patch ?? 0);

    /// <summary>Returns the pattern text: empty, <c>M</c>, <c>M.m</c> or <c>M.m.p</c>.</summary>
    public override string ToString() =>
        (Major, Minor, Patch) switch
        {
            (null, _, _) => string.Empty,
            ({ } major, null, _) => $"{major}",
            ({ } major, { } minor, null) => $"{major}.{minor}",
            ({ } major, { } minor, { } patch) => $"{major}.{minor}.{patch}",
        };
}
