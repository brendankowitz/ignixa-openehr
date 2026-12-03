// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>
/// One attribute of an RM class as seen from that class, with types in the class's own generic
/// parameter space.
/// </summary>
/// <param name="Name">RM attribute name.</param>
/// <param name="ClrName">CLR property name, fixed by <paramref name="DeclaringClass"/>.</param>
/// <param name="RmType">Most-derived BMM declaration of the type (redefinitions narrow it).</param>
/// <param name="IsMandatory">Most-derived BMM <c>is_mandatory</c>.</param>
/// <param name="Cardinality">Most-derived BMM cardinality; containers only.</param>
/// <param name="ClrType">
/// Type of the CLR property: the first (root-most) BMM declaration, because C# classes are
/// invariant and the property is declared once.
/// </param>
/// <param name="DeclaredMandatory">
/// <c>is_mandatory</c> where the CLR property is declared; decides whether a value-type property is
/// nullable.
/// </param>
/// <param name="Documentation">BMM documentation of the first declaration.</param>
/// <param name="DeclaringClass">RM class whose CLR type declares the property.</param>
internal sealed record RmAttribute(
    string Name,
    string ClrName,
    BmmType RmType,
    bool IsMandatory,
    BmmCardinality? Cardinality,
    BmmType ClrType,
    bool DeclaredMandatory,
    string? Documentation,
    string DeclaringClass)
{
    public RmAttribute Substitute(IReadOnlyDictionary<string, BmmType> arguments) =>
        arguments.Count == 0
            ? this
            : this with { RmType = BmmTypes.Substitute(RmType, arguments), ClrType = BmmTypes.Substitute(ClrType, arguments) };
}
