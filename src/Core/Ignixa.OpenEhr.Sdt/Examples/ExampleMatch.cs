// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>
/// The ordinal text comparisons of example generation, charged by what they read: template text and a caller's
/// terminology rows have no length bound of their own, so a comparison is paid for in proportion to the characters it
/// may scan, before it scans them.
/// </summary>
internal static class ExampleMatch
{
    /// <summary>
    /// Whether <paramref name="value"/> and <paramref name="expected"/> are ordinally equal. Different lengths are told
    /// apart in constant time, uncharged; an equal-length comparison is charged <see cref="SdtLedger.ScanUnits"/> of the
    /// length before it is made (<c>work-limit</c>).
    /// </summary>
    public static bool Equal(SdtLedger ledger, string value, string expected)
    {
        if (value.Length != expected.Length)
        {
            return false;
        }

        ledger.ChargeWork(SdtLedger.ScanUnits(value.Length));
        return string.Equals(value, expected, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="value"/> sorts ordinally before <paramref name="other"/>, charged
    /// <see cref="SdtLedger.ScanUnits"/> of the shorter length, the most the comparison reads, before it is made
    /// (<c>work-limit</c>).
    /// </summary>
    public static bool Precedes(SdtLedger ledger, string value, string other)
    {
        ledger.ChargeWork(SdtLedger.ScanUnits(Math.Min(value.Length, other.Length)));
        return string.CompareOrdinal(value, other) < 0;
    }
}
