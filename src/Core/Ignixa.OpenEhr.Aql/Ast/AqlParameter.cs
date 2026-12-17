// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>A query parameter <c>$name</c>; <see cref="Name"/> excludes the <c>$</c>.</summary>
public sealed class AqlParameter : AqlOperand
{
    public AqlParameter(string name, AqlPosition position)
        : base(position)
    {
        if (!AqlSyntax.IsParameterName(name))
        {
            throw new ArgumentException($"'{name}' is not a valid parameter name.", nameof(name));
        }

        Name = name;
    }

    public string Name { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitParameter(this, context);

    public override string ToString() => "$" + Name;
}
