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
}
