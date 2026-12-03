// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// One enumeration item. <see cref="Value"/> is the BMM <c>item_values</c> entry: an integer (as
/// invariant text) for integer enumerations, a string for string enumerations. When BMM gives no
/// values, an integer item takes its 0-based position and a string item its name.
/// </summary>
internal sealed record BmmEnumerationItem(string Name, string Value);
