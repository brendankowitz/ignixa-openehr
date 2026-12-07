// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The shared shape of the date, date-time and time constraints. Range bounds and the assumed value keep
/// their original ISO 8601 lexical form.
/// </summary>
/// <param name="Pattern">The openEHR date/time constraint pattern, such as <c>yyyy-mm-??</c>, or <see langword="null"/>.</param>
/// <param name="TimezoneValidity">The timezone validity, or <see langword="null"/> when absent.</param>
/// <param name="Range">The allowed range, or <see langword="null"/>.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public abstract record CTemporal(string? Pattern, TimezoneValidity? TimezoneValidity, Iso8601Interval? Range, string? AssumedValue) : CPrimitive;
