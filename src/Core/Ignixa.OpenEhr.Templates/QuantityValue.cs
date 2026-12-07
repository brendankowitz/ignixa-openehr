// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>
/// The assumed value of a <see cref="CDvQuantity"/>. Only magnitude, units and precision are kept; other
/// <c>DV_QUANTITY</c> elements in the assumed value are ignored.
/// </summary>
/// <param name="Magnitude">The magnitude.</param>
/// <param name="Units">The units.</param>
/// <param name="Precision">The precision, or <see langword="null"/> when absent.</param>
public sealed record QuantityValue(double Magnitude, string Units, int? Precision);
