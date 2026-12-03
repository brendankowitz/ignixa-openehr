// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>The SELECT clause; <see cref="Distinct"/> applies to whole rows.</summary>
public sealed class AqlSelect : AqlNode
{
    public AqlSelect(bool distinct, ImmutableArray<AqlColumn> columns, AqlPosition position)
        : base(position)
    {
        if (columns.IsDefaultOrEmpty)
        {
            throw new ArgumentException("SELECT has at least one column.", nameof(columns));
        }

        Distinct = distinct;
        Columns = columns;
    }

    public bool Distinct { get; }

    public ImmutableArray<AqlColumn> Columns { get; }

    public override string ToString() => "SELECT " + (Distinct ? "DISTINCT " : string.Empty) + string.Join(", ", Columns);
}
