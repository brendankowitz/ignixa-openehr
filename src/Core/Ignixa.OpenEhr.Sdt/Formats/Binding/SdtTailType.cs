// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The RM type a descriptor-owned sub-path has reached: a type name, and for an interval or a reference range the type
/// of its bounds (<c>DV_QUANTITY</c> for the <c>_normal_range</c> of a quantity).
/// </summary>
/// <param name="Name">The RM type name, without generic arguments.</param>
/// <param name="Bound">The bound type of an interval or reference range, or <see langword="null"/>.</param>
internal readonly record struct SdtTailType(string Name, string? Bound);
