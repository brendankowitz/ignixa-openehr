// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A string constraint (AOM <c>C_STRING</c>).</summary>
/// <param name="Pattern">The regular expression, as written, or <see langword="null"/>.</param>
/// <param name="List">The allowed values, in document order; empty when unconstrained.</param>
/// <param name="ListOpen">The optional <c>list_open</c> flag, or <see langword="null"/> when absent.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public sealed record CString(string? Pattern, IReadOnlyList<string> List, bool? ListOpen, string? AssumedValue) : CPrimitive;
