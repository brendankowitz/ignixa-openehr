// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Templates;

/// <summary>A date constraint (AOM <c>C_DATE</c>).</summary>
/// <param name="Pattern">The openEHR date constraint pattern, such as <c>yyyy-mm-??</c>, or <see langword="null"/>.</param>
/// <param name="TimezoneValidity">The timezone validity, or <see langword="null"/> when absent.</param>
/// <param name="Range">The allowed range, or <see langword="null"/>.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Mirrors the AOM 1.4 class C_DATE; CDate is only a Visual Basic keyword.")]
public sealed record CDate(string? Pattern, TimezoneValidity? TimezoneValidity, Iso8601Interval? Range, string? AssumedValue)
    : CTemporal(Pattern, TimezoneValidity, Range, AssumedValue);
