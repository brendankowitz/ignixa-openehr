// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A time constraint (AOM <c>C_TIME</c>).</summary>
/// <param name="Pattern">The openEHR time constraint pattern, such as <c>HH:MM:??</c>, or <see langword="null"/>.</param>
/// <param name="TimezoneValidity">The timezone validity, or <see langword="null"/> when absent.</param>
/// <param name="Range">The allowed range, or <see langword="null"/>.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public sealed record CTime(string? Pattern, TimezoneValidity? TimezoneValidity, Iso8601Interval? Range, string? AssumedValue)
    : CTemporal(Pattern, TimezoneValidity, Range, AssumedValue);
