// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>The SELECT clause; <see cref="Distinct"/> applies to whole rows. <see cref="Top"/> is null when not written.</summary>
public sealed class AqlSelect : AqlNode
{
    public AqlSelect(bool distinct, ImmutableArray<AqlColumn> columns, AqlPosition position)
        : this(distinct, null, columns, position)
    {
    }

    public AqlSelect(bool distinct, AqlTop? top, ImmutableArray<AqlColumn> columns, AqlPosition position)
        : base(position)
    {
        if (columns.IsDefaultOrEmpty)
        {
            throw new ArgumentException("SELECT has at least one column.", nameof(columns));
        }

        Distinct = distinct;
        Top = top;
        Columns = columns;
    }

    public bool Distinct { get; }

    public AqlTop? Top { get; }

    public ImmutableArray<AqlColumn> Columns { get; }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitSelect(this, context);

    public override string ToString() =>
        "SELECT " + (Distinct ? "DISTINCT " : string.Empty) + (Top is null ? string.Empty : Top + " ") + string.Join(", ", Columns);
}
