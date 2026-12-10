// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Parses a JSON or <c>double.ToString("R")</c> number lexeme into a <see cref="decimal"/> only when the decimal
/// holds exactly the value the lexeme names, so a number is never rounded on the way in or out.
/// </summary>
internal static class AqlExactNumber
{
    private const int MaxSignificantDigits = 28;
    private const int MaxExponentDigits = 5;

    /// <summary>
    /// Parses <paramref name="lexeme"/> (an optional sign, digits with an optional fraction, and an optional
    /// exponent). Fails when the lexeme is malformed, or when its value needs more than 28 significant digits or
    /// more than 28 decimal places.
    /// </summary>
    public static bool TryParse(string lexeme, out decimal value)
    {
        value = 0m;
        int i = 0;
        bool negative = false;
        if (i < lexeme.Length && lexeme[i] is '-' or '+')
        {
            negative = lexeme[i] == '-';
            i++;
        }

        var digits = new StringBuilder();
        int fractionDigits = 0;
        bool afterPoint = false;
        for (; i < lexeme.Length && lexeme[i] is (>= '0' and <= '9') or '.'; i++)
        {
            if (lexeme[i] == '.')
            {
                if (afterPoint)
                {
                    return false;
                }

                afterPoint = true;
                continue;
            }

            digits.Append(lexeme[i]);
            fractionDigits += afterPoint ? 1 : 0;
        }

        if (digits.Length == 0 || !TryParseExponent(lexeme, i, out int exponent))
        {
            return false;
        }

        // value = digits * 10^power, with digits stripped to its significant run.
        int power = exponent - fractionDigits;
        string significant = digits.ToString().TrimStart('0');
        if (significant.Length == 0)
        {
            return true;
        }

        string trimmed = significant.TrimEnd('0');
        power += significant.Length - trimmed.Length;
        if (trimmed.Length > MaxSignificantDigits)
        {
            return false;
        }

        if (power >= 0)
        {
            if (trimmed.Length + power > MaxSignificantDigits)
            {
                return false;
            }

            value = Signed(decimal.Parse(trimmed + new string('0', power), CultureInfo.InvariantCulture), negative);
            return true;
        }

        if (-power > MaxSignificantDigits)
        {
            return false;
        }

        int[] bits = decimal.GetBits(decimal.Parse(trimmed, CultureInfo.InvariantCulture));
        value = new decimal(bits[0], bits[1], bits[2], negative, (byte)-power);
        return true;
    }

    private static decimal Signed(decimal value, bool negative) => negative ? -value : value;

    private static bool TryParseExponent(string lexeme, int start, out int exponent)
    {
        exponent = 0;
        if (start == lexeme.Length)
        {
            return true;
        }

        if (lexeme[start] is not ('e' or 'E'))
        {
            return false;
        }

        int i = start + 1;
        bool negative = false;
        if (i < lexeme.Length && lexeme[i] is '-' or '+')
        {
            negative = lexeme[i] == '-';
            i++;
        }

        int count = lexeme.Length - i;
        if (count is < 1 or > MaxExponentDigits)
        {
            return false;
        }

        for (; i < lexeme.Length; i++)
        {
            if (lexeme[i] is not (>= '0' and <= '9'))
            {
                return false;
            }

            exponent = (exponent * 10) + (lexeme[i] - '0');
        }

        exponent = negative ? -exponent : exponent;
        return true;
    }
}
