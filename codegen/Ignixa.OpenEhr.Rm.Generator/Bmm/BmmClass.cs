// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm.Generator.Bmm;

/// <summary>
/// A BMM class or primitive type after include resolution. <see cref="FunctionTypeNames"/> holds
/// every type name mentioned in function signatures; it is used only to decide which BASE classes
/// are reachable.
/// </summary>
internal sealed record BmmClass(
    string Name,
    string SchemaId,
    string? Package,
    bool IsAbstract,
    bool IsPrimitive,
    IReadOnlyList<string> Ancestors,
    IReadOnlyList<BmmGenericParameter> GenericParameters,
    IReadOnlyList<BmmProperty> Properties,
    IReadOnlyList<string> FunctionTypeNames,
    BmmEnumeration? Enumeration);
