// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

/// <summary>One item of a BMM enumeration registered in <see cref="RmTypeRegistry"/>.</summary>
/// <param name="Name">The BMM item name, e.g. <c>pk_ratio</c>.</param>
/// <param name="RmValue">
/// The RM value: an <see cref="int"/> for integer enumerations (<c>PROPORTION_KIND</c>: <c>0</c>), a
/// <see cref="string"/> for string enumerations (<c>VIEW_STATUS</c>: <c>"active"</c>).
/// </param>
/// <param name="ClrValue">The boxed member of the generated C# enum, e.g. <c>ProportionKind.PkRatio</c>.</param>
public sealed record RmEnumerationItem(string Name, object RmValue, object ClrValue);
