// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>
/// An in-scope RM or BASE class. <see cref="Ancestors"/> and <see cref="Attributes"/> use the
/// class's own formal generic parameters.
/// </summary>
/// <param name="Bmm">The BMM definition.</param>
/// <param name="ClrName">CLR type name without generic arity.</param>
/// <param name="GenericParameters">Formal generic parameters, in BMM order.</param>
/// <param name="Ancestors">Direct RM/BASE ancestors in BMM order, closed in this class's parameter space.</param>
/// <param name="ClrBase">The ancestor the CLR class derives from, or null.</param>
/// <param name="Attributes">
/// All attributes: inherited first (ancestors in BMM order, root-most first), then own, in BMM
/// declaration order. A redefinition keeps the position of the first declaration.
/// </param>
internal sealed record RmClass(
    BmmClass Bmm,
    string ClrName,
    IReadOnlyList<RmGenericParameter> GenericParameters,
    IReadOnlyList<BmmNamedType> Ancestors,
    BmmNamedType? ClrBase,
    IReadOnlyList<RmAttribute> Attributes)
{
    public string Name => Bmm.Name;

    public bool IsGeneric => GenericParameters.Count > 0;

    /// <summary>A BMM enumeration, generated as a C# <c>enum</c> and registered as a value type.</summary>
    public bool IsEnumeration => Bmm.Enumeration is not null;

    /// <summary>Attributes whose CLR property this class declares.</summary>
    public IEnumerable<RmAttribute> DeclaredAttributes => Attributes.Where(a => a.DeclaringClass == Name);

    public IReadOnlyDictionary<string, BmmType> ArgumentMap(IReadOnlyList<BmmType> arguments) =>
        GenericParameters
            .Select((parameter, index) => (parameter.Name, Argument: arguments[index]))
            .ToDictionary(p => p.Name, p => p.Argument, StringComparer.Ordinal);
}
