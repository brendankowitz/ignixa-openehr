// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// A range of UTF-16 code units in one decoded string (a field key, a compact value or a nested path). The end of the
/// string is a zero-length span at its length.
/// </summary>
public readonly record struct SdtSpan
{
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="start"/> or <paramref name="length"/> is negative, or the span ends after <see cref="int.MaxValue"/>.
    /// </exception>
    public SdtSpan(int start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, int.MaxValue - start);
        Start = start;
        Length = length;
    }

    /// <summary>Gets the offset of the first code unit.</summary>
    public int Start { get; }

    /// <summary>Gets the number of code units; zero at the end of the string.</summary>
    public int Length { get; }

    /// <summary>Gets the offset just past the span.</summary>
    public int End => Start + Length;
}
