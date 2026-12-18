// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Converts tokenized numbers to integer or real literals. Scientific notation always produces a real; values that
/// cannot be held exactly are refused rather than rounded.
/// </summary>
internal static class AqlNumberLiteral
{
    private static readonly UInt128 MaxDecimalCoefficient = (UInt128.One << 96) - 1;

    /// <summary>True when number text carries an exponent: only a number token can contain 'e' or 'E'.</summary>
    public static bool HasExponent(ReadOnlySpan<char> text) => text.IndexOfAny('e', 'E') >= 0;

    /// <summary>Returns the literal for <paramref name="text"/>, or the issue that rules it out.</summary>
    public static (AqlLiteral? Literal, AqlIssue? Issue) Create(string text, AqlPosition position)
    {
        int exponent = text.AsSpan().IndexOfAny('e', 'E');
        if (exponent >= 0)
        {
            return TryCreateScientific(text.AsSpan(), exponent, out decimal scientific)
                ? (new AqlRealLiteral(scientific, position), null)
                : (null, new AqlIssue(
                    AqlIssueKind.Unsupported,
                    "Scientific literal cannot be represented exactly as a decimal.",
                    position,
                    "scientific literal beyond decimal range or precision"));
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

    private static bool TryCreateScientific(ReadOnlySpan<char> text, int exponentIndex, out decimal value)
    {
        value = decimal.Zero;
        bool negative = text[0] == '-';
        ReadOnlySpan<char> mantissa = text[(negative ? 1 : 0)..exponentIndex];
        int dot = mantissa.IndexOf('.');
        int fractionalDigits = dot < 0 ? 0 : mantissa.Length - dot - 1;
        int end = mantissa.Length;
        int trailingZeros = 0;
        while (end > 0 && mantissa[end - 1] is '0' or '.')
        {
            if (mantissa[--end] == '0')
            {
                trailingZeros++;
            }
        }

        if (end == 0)
        {
            return true; // Zero is exact at any exponent, including exponents too large to read.
        }

        // Even after the mantissa's decimal point and trailing zeros are accounted for, an exponent outside
        // this bound puts a nonzero digit outside System.Decimal's range. No exponent-sized work is needed.
        if (!TryReadExponent(text[(exponentIndex + 1)..], mantissa.Length + 28, out int exponent))
        {
            return false;
        }

        int scale = fractionalDigits - trailingZeros - exponent;
        if (scale is < -28 or > 28)
        {
            return false;
        }

        UInt128 coefficient = 0;
        foreach (char digit in mantissa[..end])
        {
            if (digit != '.')
            {
                coefficient = (coefficient * 10) + (uint)(digit - '0');
                if (coefficient > MaxDecimalCoefficient)
                {
                    return false;
                }
            }
        }

        // The intermediate fits UInt128 because the previous coefficient fit 96 bits.
        for (; scale < 0; scale++)
        {
            coefficient *= 10;
            if (coefficient > MaxDecimalCoefficient)
            {
                return false;
            }
        }

        value = new decimal(
            unchecked((int)coefficient),
            unchecked((int)(coefficient >> 32)),
            unchecked((int)(coefficient >> 64)),
            negative,
            (byte)scale);
        return true;
    }

    private static bool TryReadExponent(ReadOnlySpan<char> suffix, int bound, out int exponent)
    {
        bool negative = suffix[0] == '-';
        ReadOnlySpan<char> digits = suffix[0] is '-' or '+' ? suffix[1..] : suffix;
        exponent = 0;
        foreach (char digit in digits)
        {
            // The parser bounds input length; bound * 10 fits in an int.
            exponent = (exponent * 10) + (digit - '0');
            if (exponent > bound)
            {
                return false;
            }
        }

        exponent = negative ? -exponent : exponent;
        return true;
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
                || (significand.Length == 29 && UInt128.Parse(significand, CultureInfo.InvariantCulture) <= MaxDecimalCoefficient));
    }
}
