// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// A root BMM schema merged with its includes. <see cref="Classes"/> holds classes and primitive
/// types from every schema; where a name is defined more than once, the including schema wins.
/// </summary>
internal sealed record BmmSchema(string RootSchemaId, IReadOnlyDictionary<string, BmmClass> Classes)
{
    public BmmClass this[string name] =>
        Classes.TryGetValue(name, out var bmmClass)
            ? bmmClass
            : throw new InvalidDataException($"BMM type '{name}' is not defined in schema {RootSchemaId} or its includes.");
}
