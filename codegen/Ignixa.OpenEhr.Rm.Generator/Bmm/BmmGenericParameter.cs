// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>A formal generic parameter; <see cref="ConformsTo"/> is null when BMM gives no constraint.</summary>
internal sealed record BmmGenericParameter(string Name, string? ConformsTo);
