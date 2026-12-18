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
/// the cause, and the candidate kept exactly the steps the live legacy parser completes before that position;
/// anything else is <see cref="FhirPathDivergence.Unexpected"/>.
/// </summary>
internal static partial class FhirPathDivergenceClassifier
{
    public static FhirPathDivergence Classify(string text, FhirPathOutcome legacy, FhirPathOutcome candidate)
    {
        if (candidate.Equals(legacy))
        {
            return FhirPathDivergence.Identical;
        }

        if (candidate.Error is null || candidate.Chunks is not null || candidate.Start != legacy.Start)
        {
            return FhirPathDivergence.Unexpected;
        }

        var match = CandidateMessage().Match(candidate.Error);
        if (!match.Success || match.NextMatch().Success)
        {
            return FhirPathDivergence.Unexpected;
        }

        var origin = candidate.Start ?? 0;
        var position = int.Parse(match.Groups["position"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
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
            && candidate.Steps.SequenceEqual(FhirPathOutcome.Legacy(text[..position], legacy.Start).Steps)
            && (legacy.Error is not null || candidate.Steps.Count < legacy.Steps.Count)
            && !(legacy.Error is not null && CandidateMessage().Match(legacy.Error) is { Success: true } legacyAt
                 && int.Parse(legacyAt.Groups["position"].Value, NumberStyles.None, CultureInfo.InvariantCulture) < position)
            ? narrowing
            : FhirPathDivergence.Unexpected;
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
            return integer.Success && integer.Index == position
                && !int.TryParse(integer.Groups["digits"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                ? FhirPathDivergence.Int32Overflow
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
                "as" or "is" or "in" or "contains" when TypeArgumentOpens(text, position) => FhirPathDivergence.ReservedName,
                _ => FhirPathDivergence.Unexpected,
            };
        }

        if (error == $"where() compares with a string that escapes a UTF-16 surrogate at position {position}")
        {
            var escape = SurrogateEscape().Match(text, position);
            return escape.Success && escape.Index == position && char.IsSurrogate((char)Convert.ToInt32(escape.Groups["unit"].Value, 16))
                ? FhirPathDivergence.EscapedSurrogate
                : FhirPathDivergence.Unexpected;
        }

        return error == $"where() has more than {PublishedFhirPathParser.MaxWherePathNames} names in its path at position {position}"
            && position > 0 && text[position - 1] == '.' && NameAt(text, origin, position) is not null
            ? FhirPathDivergence.WherePathBound
            : FhirPathDivergence.Unexpected;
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

    private static bool TypeArgumentOpens(string text, int position)
    {
        var before = text.AsSpan(0, position);
        if (before.EndsWith("FHIR."))
        {
            before = before[..^"FHIR.".Length];
        }

        return before.EndsWith("ofType(") || before.EndsWith("as(");
    }

    // Every candidate message carries exactly one position; the templates themselves are compared exactly below.
    [GeneratedRegex(@"\bat position (?<position>[0-9]+)\b")]
    private static partial Regex CandidateMessage();

    [GeneratedRegex(@"\G-?(?<digits>[0-9]+)(?![.0-9])")]
    private static partial Regex IntegerLiteral();

    [GeneratedRegex(@"\G-?[0-9]+\.[0-9]+")]
    private static partial Regex DecimalLiteral();

    [GeneratedRegex(@"\G\\u(?<unit>[0-9A-Fa-f]{4})")]
    private static partial Regex SurrogateEscape();

    [GeneratedRegex(@"\G[A-Za-z][A-Za-z0-9_]*")]
    private static partial Regex LegacyName();
}
