// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// A BMM type expression: either <see cref="BmmNamedType"/> (a class, primitive or formal generic
/// parameter, possibly with generic arguments) or <see cref="BmmContainerType"/>.
/// </summary>
internal abstract record BmmType;
