// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// A BMM enumeration class (<c>P_BMM_ENUMERATION_INTEGER</c> or <c>P_BMM_ENUMERATION_STRING</c>), with its
/// items in BMM order.
/// </summary>
internal sealed record BmmEnumeration(bool IsInteger, IReadOnlyList<BmmEnumerationItem> Items);
