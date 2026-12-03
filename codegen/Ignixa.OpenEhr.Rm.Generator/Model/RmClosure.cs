// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>
/// A registered type: a non-generic class, or a generic class closed over concrete arguments
/// (<c>Any</c> stands for an unconstrained argument and maps to <see cref="object"/>).
/// </summary>
internal sealed record RmClosure(RmClass Class, IReadOnlyList<BmmType> Arguments)
{
    public BmmNamedType Type => new(Class.Name, Arguments);

    public string RmName => BmmTypes.RmName(Type);

    public IReadOnlyDictionary<string, BmmType> ArgumentMap => Class.ArgumentMap(Arguments);
}
