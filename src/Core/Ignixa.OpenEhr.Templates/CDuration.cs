// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A duration constraint (AOM <c>C_DURATION</c>). Range bounds and the assumed value keep their ISO 8601 lexical form.</summary>
/// <param name="Pattern">The openEHR duration constraint pattern, such as <c>PTm</c>, or <see langword="null"/>.</param>
/// <param name="Range">The allowed range, or <see langword="null"/>.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public sealed record CDuration(string? Pattern, Iso8601Interval? Range, string? AssumedValue) : CPrimitive;
