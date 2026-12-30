// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Numerics;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// The exact value of a JSON number, normalized from its text (no floating point): sign, significant digits without
/// leading or trailing zeros, and the power of ten they are scaled by. 17, 17.0 and 1.7e1 are equal; 1e-400 is not 0.
/// </summary>
internal readonly record struct ExactNumber(bool Negative, string Digits, BigInteger Exponent)
{
    public static ExactNumber Parse(string text)
    {
        var negative = text.StartsWith('-', StringComparison.Ordinal);
        var unsigned = negative ? text[1..] : text;
        var exponentAt = unsigned.IndexOfAny(['e', 'E']);
        var mantissa = exponentAt < 0 ? unsigned : unsigned[..exponentAt];
        var exponent = exponentAt < 0 ? BigInteger.Zero : BigInteger.Parse(unsigned[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var fraction = point < 0 ? string.Empty : mantissa[(point + 1)..];
        var digits = ((point < 0 ? mantissa : mantissa[..point]) + fraction).TrimStart('0');
        exponent -= fraction.Length;
        var significant = digits.TrimEnd('0');
        exponent += digits.Length - significant.Length;
        return significant.Length == 0 ? new ExactNumber(false, string.Empty, BigInteger.Zero) : new ExactNumber(negative, significant, exponent);
    }
}
