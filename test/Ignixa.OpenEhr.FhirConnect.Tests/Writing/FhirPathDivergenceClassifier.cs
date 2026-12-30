// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.FhirConnect.Writing;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>
/// Decides how a candidate outcome relates to the legacy outcome for the same input. A divergence is approved only
/// when the candidate's message is one of the fixed templates, the source text at its position independently shows
/// the cause, and the candidate kept exactly the steps legacy completes on the text before that position; anything
/// else is <see cref="FhirPathDivergence.Unexpected"/>.
/// </summary>
internal static partial class FhirPathDivergenceClassifier
{
    /// <param name="text">The input both parsers read.</param>
    /// <param name="legacy">The legacy outcome (live, or recorded in the fixture).</param>
    /// <param name="candidate">The candidate outcome.</param>
    /// <param name="legacyPrefixSteps">
    /// The steps legacy completes on <c>text[..offset]</c> (from <c>legacy.Start</c> when set), or null when that is
    /// unknown. The fuzz passes the live legacy parser; the fixture replays the steps it recorded at the divergence
    /// offset, so classification never needs the legacy parser once it is retired.
    /// </param>
    public static FhirPathDivergence Classify(
        string text, FhirPathOutcome legacy, FhirPathOutcome candidate, Func<int, IReadOnlyList<string>?> legacyPrefixSteps)
    {
        if (candidate.Equals(legacy))
        {
            return FhirPathDivergence.Identical;
        }

        if (candidate.Error is null || candidate.Chunks is not null || candidate.Start != legacy.Start)
        {
            return FhirPathDivergence.Unexpected;
        }

        if (MessagePosition(candidate.Error) is not { } position)
        {
            return FhirPathDivergence.Unexpected;
        }

        var origin = candidate.Start ?? 0;
        if (position < origin || position > text.Length)
        {
            return FhirPathDivergence.Unexpected;
        }

        var reworded = RewordedLegacyMessage(text, origin, position, candidate.Error);
        if (reworded is not null)
        {
            return legacy.Error == reworded && legacy.Chunks is null && candidate.Steps.SequenceEqual(legacy.Steps)
                ? FhirPathDivergence.Reworded
                : FhirPathDivergence.Unexpected;
        }

        var narrowing = Narrowing(text, origin, position, candidate.Error);
        return narrowing != FhirPathDivergence.Unexpected
            && legacyPrefixSteps(position) is { } prefix && candidate.Steps.SequenceEqual(prefix)
            && (legacy.Error is not null || candidate.Steps.Count < legacy.Steps.Count)
            && !(legacy.Error is not null && CandidateMessage().Match(legacy.Error) is { Success: true } legacyAt
                 && int.Parse(legacyAt.Groups["position"].Value, NumberStyles.None, CultureInfo.InvariantCulture) < position)
            ? narrowing
            : FhirPathDivergence.Unexpected;
    }

    /// <summary>The single position a candidate message carries, or null when it carries none or several.</summary>
    public static int? MessagePosition(string error)
    {
        var match = CandidateMessage().Match(error);
        return match.Success && !match.NextMatch().Success
            ? int.Parse(match.Groups["position"].Value, NumberStyles.None, CultureInfo.InvariantCulture)
            : null;
    }

    // The legacy message a positioned rewording replaces, when the text at the position is what that message describes.
    private static string? RewordedLegacyMessage(string text, int origin, int position, string error)
    {
        var rest = text.AsSpan(position);
        return error switch
        {
            _ when error == $"an occurrence has more than one ofType()/as() step at position {position}"
                && (rest.StartsWith("ofType(") || rest.StartsWith("as(")) => "an occurrence has more than one ofType()/as() step",
            _ when error == $"where() must follow an element name at position {position}" && rest.StartsWith("where(") =>
                "where() must follow an element name",
            _ when error == $"the path ends with '.' at position {position}" && position == text.Length - 1 && text[position] == '.' =>
                "the path ends with '.'",
            _ when error == $"the path ends unexpectedly at position {position}" && position == text.Length => "the path ends unexpectedly",
            _ when error == $"the string literal is not terminated at position {position}" && rest.StartsWith("'") =>
                "the string literal is not terminated",
            _ when error == $"the string literal ends inside an escape at position {position}" && position == text.Length - 1 && text[position] == '\\' =>
                "the string literal ends inside an escape",
            _ when error == $"the function at position {position} is not supported (only ofType, as and where are)"
                && NameAt(text, origin, position) is { } name && rest[name.Length..].StartsWith("(") =>
                $"the function '{name}()' is not supported (only ofType, as and where are)",
            _ => null,
        };
    }

    private static FhirPathDivergence Narrowing(string text, int origin, int position, string error)
    {
        if (error == $"where() compares with an integer outside the 32-bit range at position {position}")
        {
            var integer = IntegerLiteral().Match(text, position);
            return integer.Success && integer.Index == position && !IsInt32Minimum(integer)
                && !int.TryParse(integer.Groups["digits"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                ? FhirPathDivergence.Int32Overflow
                : FhirPathDivergence.Unexpected;
        }

        if (error == $"where() compares with the 32-bit minimum integer, whose unsigned magnitude is not a FHIRPath integer literal, at position {position}")
        {
            var integer = IntegerLiteral().Match(text, position);
            return integer.Success && integer.Index == position && IsInt32Minimum(integer)
                ? FhirPathDivergence.Int32Minimum
                : FhirPathDivergence.Unexpected;
        }

        if (error == $"where() compares with a decimal outside the supported range at position {position}")
        {
            var number = DecimalLiteral().Match(text, position);
            return number.Success && number.Index == position
                && !decimal.TryParse(number.ValueSpan, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)
                ? FhirPathDivergence.DecimalOutOfRange
                : FhirPathDivergence.Unexpected;
        }

        if (error == $"the name at position {position} is a reserved FHIRPath keyword")
        {
            return NameAt(text, origin, position) switch
            {
                "and" or "or" or "xor" or "implies" or "div" or "mod" or "true" or "false" => FhirPathDivergence.ReservedName,
                "as" or "is" or "in" or "contains" when TypeArgumentOpens(text, origin, position) => FhirPathDivergence.ReservedName,
                _ => FhirPathDivergence.Unexpected,
            };
        }

        if (error == $"where() compares with a string that escapes a UTF-16 surrogate pair at position {position}")
        {
            return EscapedUnitAt(text, position) is { } high && char.IsHighSurrogate(high)
                && EscapedUnitAt(text, position + 6) is { } low && char.IsLowSurrogate(low)
                ? FhirPathDivergence.EscapedSurrogatePair
                : FhirPathDivergence.Unexpected;
        }

        if (error == $"where() compares with a string that escapes a lone UTF-16 surrogate at position {position}")
        {
            return EscapedUnitAt(text, position) is { } unit && char.IsSurrogate(unit)
                && !(char.IsHighSurrogate(unit) && EscapedUnitAt(text, position + 6) is { } next && char.IsLowSurrogate(next))
                ? FhirPathDivergence.LoneEscapedSurrogate
                : FhirPathDivergence.Unexpected;
        }

        // Rule (e): the refused name must be the 65th of a where() path, i.e. the source between the parse origin and
        // the position must end with an actual where( call followed by exactly 64 dotted names.
        return error == $"where() has more than {PublishedFhirPathParser.MaxWherePathNames} names in its path at position {position}"
            && WherePathBeforeBound().IsMatch(text.AsSpan(origin, position - origin))
            && NameAt(text, origin, position) is not null
            ? FhirPathDivergence.WherePathBound
            : FhirPathDivergence.Unexpected;
    }

    private static bool IsInt32Minimum(Match integer) =>
        integer.Value.StartsWith('-', StringComparison.Ordinal) && integer.Groups["digits"].Value.TrimStart('0') == "2147483648";

    // The UTF-16 unit a \uXXXX escape at the position denotes, when the backslash there is not itself escaped.
    private static char? EscapedUnitAt(string text, int position)
    {
        var escape = UnitEscape().Match(text, position);
        if (!escape.Success || escape.Index != position)
        {
            return null;
        }

        var backslashesBefore = 0;
        while (position - backslashesBefore > 0 && text[position - backslashesBefore - 1] == '\\')
        {
            backslashesBefore++;
        }

        return backslashesBefore % 2 == 0
            ? (char)int.Parse(escape.Groups["unit"].ValueSpan, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : null;
    }

    // A legacy name (ASCII letter, then ASCII letters, digits and '_') starting exactly at a name boundary; the parse
    // origin is one, since neither parser reads before it.
    private static string? NameAt(string text, int origin, int position)
    {
        if (position > origin && (char.IsAsciiLetterOrDigit(text[position - 1]) || text[position - 1] == '_'))
        {
            return null;
        }

        var name = LegacyName().Match(text, position);
        return name.Success && name.Index == position ? name.Value : null;
    }

    // A type argument opening at the position, read from the parse origin (a chunk suffix starts a step there).
    private static bool TypeArgumentOpens(string text, int origin, int position) =>
        TypeArgumentBefore().IsMatch(text.AsSpan(origin, position - origin));

    // Every candidate message carries exactly one position; the templates themselves are compared exactly below.
    [GeneratedRegex(@"\bat position (?<position>[0-9]+)\b")]
    private static partial Regex CandidateMessage();

    [GeneratedRegex(@"\G-?(?<digits>[0-9]+)(?![.0-9])")]
    private static partial Regex IntegerLiteral();

    [GeneratedRegex(@"\G-?[0-9]+\.[0-9]+")]
    private static partial Regex DecimalLiteral();

    [GeneratedRegex(@"\G\\u(?<unit>[0-9A-Fa-f]{4})")]
    private static partial Regex UnitEscape();

    [GeneratedRegex(@"(?:^|\.)(?:ofType|as)\((?:FHIR\.)?\z")]
    private static partial Regex TypeArgumentBefore();

    [GeneratedRegex(@"(?:^|\.)where\( *(?:[A-Za-z][A-Za-z0-9_]*\.){64}\z")]
    private static partial Regex WherePathBeforeBound();

    [GeneratedRegex(@"\G[A-Za-z][A-Za-z0-9_]*")]
    private static partial Regex LegacyName();
}
