// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Numerics;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Converts number literal text to an integer or real literal. Text has the tokenizer's number form with an optional
/// leading '-': <c>-?digits[.digits][(e|E)[+|-]digits]</c>. A value that cannot be held exactly is an issue, not a
/// rounded literal.
/// </summary>
internal static class AqlNumberLiteral
{
    private static readonly BigInteger MaxDecimalSignificand = (BigInteger.One << 96) - 1;

    /// <summary>True when number text carries an exponent: only a number token can contain 'e' or 'E'.</summary>
    public static bool HasExponent(ReadOnlySpan<char> text) => text.IndexOfAny('e', 'E') >= 0;

    public static AqlIssue UnsupportedExponent(string text, AqlPosition position) => new AqlIssue(
        AqlIssueKind.Unsupported,
        $"Number {text} uses exponent notation, which is not supported; write the value out in full.",
        position,
        "exponent notation");

    /// <summary>Returns the literal for <paramref name="text"/>, or the issue that rules it out.</summary>
    public static (AqlLiteral? Literal, AqlIssue? Issue) Create(string text, AqlPosition position)
    {
        if (HasExponent(text))
        {
            return (null, UnsupportedExponent(text, position));
        }

        if (text.Contains('.', StringComparison.Ordinal))
        {
            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal real))
            {
                return (null, new AqlIssue(AqlIssueKind.Syntax, $"Real literal {text} is out of range.", position));
            }

            return IsExactDecimal(text)
                ? (new AqlRealLiteral(real, position), null)
                : (null, new AqlIssue(
                    AqlIssueKind.Unsupported,
                    $"Real literal {text} has more precision than a decimal holds (28 fractional digits, 96-bit significand); it would be rounded.",
                    position,
                    "real literal beyond decimal precision"));
        }

        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)
            ? (new AqlIntegerLiteral(integer, position), null)
            : (null, new AqlIssue(AqlIssueKind.Syntax, $"Integer literal {text} is out of range.", position));
    }

    /// <summary>
    /// True when <paramref name="text"/> (<c>-?digits.digits</c>) has a decimal representation with no rounding: at
    /// most 28 significant fractional digits and a significand below 2^96. Trailing fractional zeros do not count, so
    /// <c>1.000…0</c> stays exact however many zeros it has.
    /// </summary>
    private static bool IsExactDecimal(string text)
    {
        ReadOnlySpan<char> unsigned = text.AsSpan().TrimStart('-');
        int dot = unsigned.IndexOf('.');
        ReadOnlySpan<char> fraction = unsigned[(dot + 1)..].TrimEnd('0');
        string significand = string.Concat(unsigned[..dot], fraction).TrimStart('0');
        return fraction.Length <= 28
            && (significand.Length < 29
                || (significand.Length == 29 && BigInteger.Parse(significand, CultureInfo.InvariantCulture) <= MaxDecimalSignificand));
    }
}
