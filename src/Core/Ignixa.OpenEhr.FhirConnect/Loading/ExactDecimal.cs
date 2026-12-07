// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Converts YAML number spellings to System.Decimal exactly, or not at all: a value that would need
/// rounding (more than 28 decimal places or more than 96 bits of mantissa) is rejected. Equal values get
/// equal results whatever the spelling (0.5, .5, 5e-1); the written scale is kept when it fits (1.10).
/// Every step is linear in the text length, so long digit runs cannot cost quadratic time.
/// </summary>
internal static class ExactDecimal
{
    private const int MaxScale = 28;
    private const int MaxDigits = 29;

    private static readonly UInt128 MaxMantissa = (UInt128.One << 96) - 1;

    /// <summary>Parses a core-schema decimal integer or float (sign, digits, optional fraction and exponent).</summary>
    public static bool TryParse(string text, out decimal value)
    {
        value = 0m;
        var span = text.AsSpan();
        var negative = span[0] == '-';
        if (span[0] is '+' or '-')
        {
            span = span[1..];
        }

        long exponent = 0;
        var exponentAt = span.IndexOfAny('e', 'E');
        if (exponentAt >= 0)
        {
            if (!int.TryParse(span[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
            {
                return false;
            }

            exponent = parsed;
            span = span[..exponentAt];
        }

        var dot = span.IndexOf('.');
        var fractionLength = dot < 0 ? 0 : span.Length - dot - 1;
        var digits = (dot < 0 ? span.ToString() : string.Concat(span[..dot], span[(dot + 1)..])).TrimStart('0');
        var writtenScale = fractionLength - exponent;
        if (digits.Length == 0)
        {
            // Zero is exact at any scale: keep the written one (0.00 stays 0.00), up to the decimal maximum. A sign
            // on zero carries no value, so -0.0 becomes 0.0.
            value = new decimal(0, 0, 0, false, (byte)Math.Clamp(writtenScale, 0, MaxScale));
            return true;
        }

        // value = significant × 10^power, with the trailing zeros of the digits folded into power.
        var significant = digits.TrimEnd('0');
        var power = (digits.Length - significant.Length) - writtenScale;
        var minimumScale = Math.Max(0, -power);
        if (minimumScale > MaxScale || significant.Length + power + minimumScale > MaxDigits)
        {
            return false;
        }

        // Keep the written scale where possible (1.10 stays 1.10), otherwise the smallest exact one.
        for (var scale = Math.Min(Math.Max(writtenScale, minimumScale), MaxScale); scale >= minimumScale; scale--)
        {
            var zeros = power + scale;
            if (significant.Length + zeros <= MaxDigits
                && TryMantissa(significant, (int)zeros, out var mantissa))
            {
                value = Create(mantissa, negative, (byte)scale);
                return true;
            }
        }

        return false;
    }

    /// <summary>Parses the digits of a 0o (radix 8) or 0x (radix 16) integer.</summary>
    public static bool TryParseRadix(ReadOnlySpan<char> digits, int radix, out decimal value)
    {
        value = 0m;
        UInt128 mantissa = 0;
        foreach (var digit in digits)
        {
            var digitValue = (uint)(char.IsAsciiDigit(digit) ? digit - '0' : char.ToLowerInvariant(digit) - 'a' + 10);
            mantissa = (mantissa * (uint)radix) + digitValue;
            if (mantissa > MaxMantissa)
            {
                return false;
            }
        }

        value = Create(mantissa, negative: false, scale: 0);
        return true;
    }

    private static bool TryMantissa(string significant, int zeros, out UInt128 mantissa)
    {
        // At most 29 digits in total, so the value always fits UInt128 (10^29 < 2^128) before the 96-bit check.
        mantissa = UInt128.Parse(significant, CultureInfo.InvariantCulture);
        for (var i = 0; i < zeros; i++)
        {
            mantissa *= 10;
        }

        return mantissa <= MaxMantissa;
    }

    private static decimal Create(UInt128 mantissa, bool negative, byte scale) =>
        new((int)(uint)mantissa, (int)(uint)(mantissa >> 32), (int)(uint)(mantissa >> 64), negative, scale);
}
