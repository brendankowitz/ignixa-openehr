// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql;

/// <summary>Lexical rules shared by the parser and the AST constructors, so both enforce the same names.</summary>
internal static partial class AqlSyntax
{
    /// <summary>AQL 1.1 reserved words, including built-in function names; matched case-insensitively.</summary>
    public static readonly FrozenSet<string> ReservedWords = new[]
    {
        "SELECT", "AS", "FROM", "CONTAINS", "WHERE", "ORDER", "BY", "LIMIT", "OFFSET", "DISTINCT",
        "AND", "OR", "NOT", "LIKE", "MATCHES", "EXISTS", "TRUE", "FALSE", "NULL", "TOP",
        "ASC", "ASCENDING", "DESC", "DESCENDING",
        "COUNT", "MIN", "MAX", "SUM", "AVG", "LENGTH", "POSITION", "SUBSTRING", "CONCAT", "CONCAT_WS",
        "ABS", "MOD", "CEIL", "FLOOR", "ROUND", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_DATE_TIME", "NOW",
        "CURRENT_TIMEZONE", "TERMINOLOGY",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>An ASCII letter or underscore, then ASCII letters, digits, or underscores.</summary>
    public static bool IsIdentifier(string? text)
    {
        if (string.IsNullOrEmpty(text) || !IsIdentifierStart(text[0]))
        {
            return false;
        }

        foreach (char c in text)
        {
            if (!IsIdentifierPart(c))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsIdentifierStart(char c) => char.IsAsciiLetter(c) || c == '_';

    public static bool IsIdentifierPart(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    /// <summary>A variable or alias: a letter, then letters, digits, or underscores, and not a reserved word.</summary>
    public static bool IsVariableName(string? text) =>
        IsIdentifier(text) && char.IsAsciiLetter(text![0]) && !ReservedWords.Contains(text);

    public static void ThrowIfNotVariableName(string? text, string parameterName)
    {
        if (!IsVariableName(text))
        {
            throw new ArgumentException($"'{text}' is not a valid variable name.", parameterName);
        }
    }

    public static bool IsParameterName(string? text) => !string.IsNullOrEmpty(text) && text.All(IsIdentifierPart);

    public static bool IsAtCode(string? text) => text is not null && AtCodePattern().IsMatch(text);

    public static bool IsArchetypeId(string? text) => text is not null && ArchetypeIdPattern().IsMatch(text);

    /// <summary>
    /// A MATCHES URI: an absolute URI, so a scheme and ':', then at least one character that is neither whitespace nor
    /// '}'. Every '%' starts a percent escape of two hex digits.
    /// </summary>
    public static bool IsMatchesUri(string? text) => text is not null && MatchesUriPattern().IsMatch(text);

    /// <summary>A URI scheme: an ASCII letter, then ASCII letters, digits, '+', '.', or '-'.</summary>
    public static bool IsUriSchemePart(char c) => char.IsAsciiLetterOrDigit(c) || c is '+' or '.' or '-';

    public static AqlTemporalKind ClassifyTemporal(string text)
    {
        if (DatePattern().IsMatch(text))
        {
            return IsCalendarDate(text) ? AqlTemporalKind.Date : AqlTemporalKind.None;
        }

        if (TimePattern().IsMatch(text))
        {
            return AqlTemporalKind.Time;
        }

        return DateTimePattern().IsMatch(text) && IsCalendarDate(text) ? AqlTemporalKind.DateTime : AqlTemporalKind.None;
    }

    private static bool IsCalendarDate(ReadOnlySpan<char> text)
    {
        var year = int.Parse(text[..4], CultureInfo.InvariantCulture);
        var month = int.Parse(text.Slice(5, 2), CultureInfo.InvariantCulture);
        var day = int.Parse(text.Slice(8, 2), CultureInfo.InvariantCulture);

        // openEHR allows year zero; .NET starts at year one and the Gregorian calendar repeats every 400 years.
        return day <= DateTime.DaysInMonth(year == 0 ? 400 : year, month);
    }

    /// <summary>Single-quotes a string, escaping backslash and quote so the lexer reads back the same value.</summary>
    public static string Quote(string value)
    {
        StringBuilder text = new StringBuilder(value.Length + 2).Append('\'');
        foreach (char c in value)
        {
            if (c is '\\' or '\'')
            {
                text.Append('\\');
            }

            text.Append(c);
        }

        return text.Append('\'').ToString();
    }

    public static string Symbol(AqlComparisonOperator comparisonOperator) => comparisonOperator switch
    {
        AqlComparisonOperator.Equal => "=",
        AqlComparisonOperator.NotEqual => "!=",
        AqlComparisonOperator.GreaterThan => ">",
        AqlComparisonOperator.GreaterThanOrEqual => ">=",
        AqlComparisonOperator.LessThan => "<",
        AqlComparisonOperator.LessThanOrEqual => "<=",
        _ => throw new ArgumentOutOfRangeException(nameof(comparisonOperator)),
    };

    public static void ThrowIfUndefined<TEnum>(TEnum value, string parameterName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Undefined value.");
        }
    }

    public static void ThrowIfFewerThanTwo<T>(ImmutableArray<T> operands, string parameterName)
        where T : class
    {
        if (operands.IsDefault || operands.Length < 2 || operands.Any(operand => operand is null))
        {
            throw new ArgumentException("A logical operator has at least two non-null operands.", parameterName);
        }
    }

    [GeneratedRegex("^(at|id)[0-9]+(\\.[0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex AtCodePattern();

    [GeneratedRegex("\\A[A-Za-z][A-Za-z0-9+.\\-]*:([^\\s}%]|%[0-9A-Fa-f]{2})+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex MatchesUriPattern();

    [GeneratedRegex(
        "^[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*-[A-Za-z][A-Za-z0-9_]*\\.[A-Za-z0-9_]+(-[A-Za-z0-9_]+)*\\.v[0-9]+(\\.[0-9]+)*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ArchetypeIdPattern();

    [GeneratedRegex("^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])$", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex("^([01][0-9]|2[0-3]):[0-5][0-9](:(?:[0-5][0-9]|60)(\\.[0-9]+)?)?(Z|[+-][0-9]{2}:[0-9]{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(
        "^[0-9]{4}-(0[1-9]|1[0-2])-(0[1-9]|[12][0-9]|3[01])T([01][0-9]|2[0-3]):[0-5][0-9](:(?:[0-5][0-9]|60)(\\.[0-9]+)?)?(Z|[+-][0-9]{2}:[0-9]{2})?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateTimePattern();
}
