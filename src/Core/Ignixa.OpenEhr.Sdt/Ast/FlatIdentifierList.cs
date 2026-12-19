// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// A compact identifier list, the value form of <c>ctx/participation_identifiers:i</c>:
/// <c>issuer::assigner::id::type</c> rows separated by <c>;</c>. It is read only; writers emit the suffix form.
/// </summary>
public sealed class FlatIdentifierList
{
    /// <param name="rows">The rows in text order; at least one.</param>
    /// <param name="span">The whole compact text.</param>
    /// <exception cref="ArgumentException">The list is uninitialized or empty, or holds a <see langword="null"/> row.</exception>
    public FlatIdentifierList(ImmutableArray<FlatIdentifierRow> rows, SdtSpan span)
    {
        Rows = FlatNodes.Elements(rows, nameof(rows));
        if (Rows.IsEmpty)
        {
            throw new ArgumentException("An identifier list has at least one row.", nameof(rows));
        }

        Span = span;
    }

    /// <summary>Gets the rows in text order.</summary>
    public ImmutableArray<FlatIdentifierRow> Rows { get; }

    /// <summary>Gets the whole compact text.</summary>
    public SdtSpan Span { get; }

    /// <summary>Calls <see cref="IFlatKeyExpressionVisitor{TContext, TOutput}.VisitIdentifierList"/>.</summary>
    public TOutput Accept<TContext, TOutput>(IFlatKeyExpressionVisitor<TContext, TOutput> visitor, TContext context)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        return visitor.VisitIdentifierList(this, context);
    }

    /// <summary>Returns the list in compact form.</summary>
    public override string ToString() => string.Join(';', Rows);
}
