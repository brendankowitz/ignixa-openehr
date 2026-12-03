// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// A class, primitive or formal generic parameter name with its generic arguments (empty for
/// non-generic types, formal parameters and bare uses of a generic class name).
/// </summary>
internal sealed record BmmNamedType(string Name, IReadOnlyList<BmmType> Arguments) : BmmType
{
    public static BmmNamedType Simple(string name) => new(name, []);
}
