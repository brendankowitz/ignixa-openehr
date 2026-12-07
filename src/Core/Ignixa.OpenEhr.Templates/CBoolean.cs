// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A boolean constraint (AOM <c>C_BOOLEAN</c>).</summary>
/// <param name="TrueValid">Whether <see langword="true"/> is allowed.</param>
/// <param name="FalseValid">Whether <see langword="false"/> is allowed.</param>
/// <param name="AssumedValue">The assumed value, or <see langword="null"/>.</param>
public sealed record CBoolean(bool TrueValid, bool FalseValid, bool? AssumedValue) : CPrimitive;
