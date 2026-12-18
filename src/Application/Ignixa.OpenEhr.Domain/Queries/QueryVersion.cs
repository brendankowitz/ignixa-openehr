// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ignixa.OpenEhr.Domain.Queries;

/// <summary>
/// The version of a stored query: SEMVER <c>major.minor.patch</c> restricted to what the ITS-REST Definition API uses,
/// three numeric parts with no pre-release or build text. Each part is a non-negative <see cref="int"/>; in text it is
/// ASCII digits with no leading zero (except <c>0</c> itself). Versions order numerically part by part, so
/// <c>1.0.10</c> follows <c>1.0.9</c>.
/// </summary>
/// <remarks>
/// <c>default(QueryVersion)</c> is the valid version <c>0.0.0</c>, so the struct has no unset state to guard against.
/// </remarks>
public readonly record struct QueryVersion : IComparable<QueryVersion>
{
    /// <summary>Initializes a new instance of the <see cref="QueryVersion"/> struct.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A part is negative.</exception>
    public QueryVersion(int major, int minor, int patch)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(major);
        ArgumentOutOfRangeException.ThrowIfNegative(minor);
        ArgumentOutOfRangeException.ThrowIfNegative(patch);
        Major = major;
        Minor = minor;
        Patch = patch;
    }

    /// <summary>Gets the major part.</summary>
    public int Major { get; }

    /// <summary>Gets the minor part.</summary>
    public int Minor { get; }

    /// <summary>Gets the patch part.</summary>
    public int Patch { get; }

    public static bool operator <(QueryVersion left, QueryVersion right) => left.CompareTo(right) < 0;

    public static bool operator <=(QueryVersion left, QueryVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >(QueryVersion left, QueryVersion right) => left.CompareTo(right) > 0;

    public static bool operator >=(QueryVersion left, QueryVersion right) => left.CompareTo(right) >= 0;

    /// <summary>Parses <paramref name="text"/> as <c>major.minor.patch</c>.</summary>
    /// <returns>True, with the version, when the text is exactly three numeric parts; otherwise false and <c>default</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, out QueryVersion version)
    {
        version = default;
        if (text is null)
        {
            return false;
        }

        string[] parts = text.Split('.');
        if (parts.Length != 3
            || !TryParsePart(parts[0], out int major)
            || !TryParsePart(parts[1], out int minor)
            || !TryParsePart(parts[2], out int patch))
        {
            return false;
        }

        version = new QueryVersion(major, minor, patch);
        return true;
    }

    /// <summary>Parses <paramref name="text"/>, which must be <c>major.minor.patch</c>.</summary>
    /// <exception cref="FormatException"><paramref name="text"/> is null or not a valid version.</exception>
    public static QueryVersion Parse(string? text) =>
        TryParse(text, out QueryVersion version)
            ? version
            : throw new FormatException("The query version is not a valid major.minor.patch version.");

    /// <summary>
    /// Compares this version with <paramref name="other"/> numerically: by major, then minor, then patch.
    /// </summary>
    public int CompareTo(QueryVersion other)
    {
        int byMajor = Major.CompareTo(other.Major);
        if (byMajor != 0)
        {
            return byMajor;
        }

        int byMinor = Minor.CompareTo(other.Minor);
        return byMinor != 0 ? byMinor : Patch.CompareTo(other.Patch);
    }

    /// <summary>
    /// Gets this version with its patch incremented, or null when the patch is already <see cref="int.MaxValue"/> (the
    /// version has no successor in its minor line; the caller refuses rather than wrapping or carrying into the minor).
    /// </summary>
    public QueryVersion? NextPatch() => Patch == int.MaxValue ? null : new QueryVersion(Major, Minor, Patch + 1);

    /// <summary>Returns <c>major.minor.patch</c>.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");

    /// <summary>
    /// Parses one version part: ASCII digits only, no sign, no leading zero unless the part is exactly <c>0</c>, and
    /// small enough for an <see cref="int"/>. Shared with <see cref="QueryVersionPattern"/>.
    /// </summary>
    internal static bool TryParsePart(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || (text.Length > 1 && text[0] == '0') || !text.All(char.IsAsciiDigit))
        {
            return false;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
