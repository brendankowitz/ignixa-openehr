// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A date-time constraint (AOM <c>C_DATE_TIME</c>).</summary>
/// <param name="Pattern">The openEHR date-time constraint pattern, such as <c>yyyy-mm-ddTHH:MM:??</c>, or <see langword="null"/>.</param>
/// <param name="TimezoneValidity">The timezone validity, or <see langword="null"/> when absent.</param>
/// <param name="Range">The allowed range, or <see langword="null"/>.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public sealed record CDateTime(string? Pattern, TimezoneValidity? TimezoneValidity, Iso8601Interval? Range, string? AssumedValue)
    : CTemporal(Pattern, TimezoneValidity, Range, AssumedValue);
