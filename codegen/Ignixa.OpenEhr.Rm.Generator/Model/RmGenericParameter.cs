// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>
/// A formal generic parameter with its effective constraint: BMM <c>conforms_to_type</c>, or, when
/// BMM omits it (POINT_EVENT, INTERVAL_EVENT), the constraint of the same-named parameter of a
/// generic ancestor. <see cref="Constraint"/> is null for unconstrained parameters.
/// </summary>
internal sealed record RmGenericParameter(string Name, string? Constraint);
