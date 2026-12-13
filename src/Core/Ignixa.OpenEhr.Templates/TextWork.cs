// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

internal static class TextWork
{
    public static long Units(string? value) => Units(value?.Length ?? 0);

    public static long Units(int length) => (length + 63L) / 64;

    public static bool EqualsOrdinal(string? value, string? expected, Action<long> spendWork)
    {
        spendWork(Units(value));
        return string.Equals(value, expected, StringComparison.Ordinal);
    }

    // A custom comparer also avoids Dictionary's nonrandomized string fast path and rehash switch.
    internal sealed class KeyComparer(Action<long> spendWork) : IEqualityComparer<string>
    {
        public bool Equals(string? left, string? right)
        {
            spendWork(Math.Max(Units(left), Units(right)));
            return StringComparer.Ordinal.Equals(left, right);
        }

        public int GetHashCode(string value)
        {
            spendWork(Units(value));
            return StringComparer.Ordinal.GetHashCode(value);
        }
    }
}
