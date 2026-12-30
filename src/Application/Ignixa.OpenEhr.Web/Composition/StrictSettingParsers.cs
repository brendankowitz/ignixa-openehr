// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Strict readers of single setting values, for the options setups that bind setting by setting: each accepts exactly one
/// documented spelling and nothing the framework parsers would also read (surrounding white space, trailing NULs, other
/// cultures' formats, numbers for enum names).
/// </summary>
internal static partial class StrictSettingParsers
{
    /// <summary>The spelling <see cref="TryParseDuration"/> reads, as setup failures state it.</summary>
    public const string DurationFormat = "[d.]hh:mm:ss[.fffffff]";

    /// <summary>The spelling <see cref="TryParseInstant"/> reads, as setup failures state it.</summary>
    public const string InstantFormat = "yyyy-MM-ddTHH:mm:ss[.fffffff] then Z or +hh:mm or -hh:mm";

    // TimeSpan.TryParse would also read a bare number as days ("30") and hh:mm ("0:30") as hours and minutes.
    private static readonly string[] DurationFormats = [@"hh\:mm\:ss", @"hh\:mm\:ss\.FFFFFFF", @"d\.hh\:mm\:ss", @"d\.hh\:mm\:ss\.FFFFFFF"];

    private static readonly string[] InstantFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mm:ssK"];

    /// <summary>Reads an optional sign then ASCII digits, within <see cref="int"/>.</summary>
    public static bool TryParseInteger(string? text, out int value)
    {
        value = 0;
        return IsInteger(text) && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Reads an optional sign then ASCII digits, within <see cref="long"/>.</summary>
    public static bool TryParseLong(string? text, out long value)
    {
        value = 0;
        return IsInteger(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Reads exactly <c>true</c> or <c>false</c> in any case: <see cref="bool.TryParse(string?, out bool)"/> also accepts
    /// surrounding white space and trailing NULs.
    /// </summary>
    public static bool TryParseBoolean(string? text, out bool value)
    {
        value = string.Equals(text, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        return value || string.Equals(text, bool.FalseString, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads a time span written <see cref="DurationFormat"/>; no sign, so never negative. A fraction has at least one
    /// digit: the framework's optional <c>F</c> digits would also read <c>00:00:01.</c>, a dot with none.
    /// </summary>
    public static bool TryParseDuration(string? text, out TimeSpan value)
    {
        value = default;
        return text is not null
            && !text.EndsWith('.', StringComparison.Ordinal)
            && TimeSpan.TryParseExact(text, DurationFormats, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Reads an instant written <see cref="InstantFormat"/>: the offset is required, so the instant never depends on the
    /// host's time zone. The layout is checked first because the framework's parser ignores trailing NULs and would read
    /// <c>K</c> without an offset.
    /// </summary>
    public static bool TryParseInstant(string? text, out DateTimeOffset value)
    {
        value = default;
        return text is not null
            && InstantPattern().IsMatch(text)
            && DateTimeOffset.TryParseExact(text, InstantFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    /// <summary>Reads one of <typeparamref name="T"/>'s names, in any case; never a number or a list of names.</summary>
    public static bool TryParseEnum<T>(string? text, out T value)
        where T : struct, Enum
    {
        value = default;
        string? name = Enum.GetNames<T>().FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));
        return name is not null && Enum.TryParse(name, ignoreCase: false, out value);
    }

    /// <summary>The names of <typeparamref name="T"/> as a failure states them: <c>A, B or C</c>.</summary>
    public static string EnumNames<T>()
        where T : struct, Enum
    {
        string[] names = Enum.GetNames<T>();
        return names.Length == 1 ? names[0] : $"{string.Join(", ", names[..^1])} or {names[^1]}";
    }

    // An optional sign then ASCII digits only: int.TryParse ignores trailing NULs whatever its NumberStyles.
    private static bool IsInteger(string? text)
    {
        ReadOnlySpan<char> digits = text is ['+' or '-', ..] ? text.AsSpan(1) : text.AsSpan();

        return !digits.IsEmpty && !digits.ContainsAnyExceptInRange('0', '9');
    }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|[+\-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex InstantPattern();
}
