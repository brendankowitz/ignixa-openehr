// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// A visitor that walks every part in key order: a composition key visits its root, segments, then suffixes; a context
/// key its field, then suffixes; an identifier list its rows. Each part's result is folded into the parent's result
/// with <see cref="Combine"/>, starting from <see cref="Seed"/>; leaves return <see cref="Seed"/>. Override only the
/// parts of interest.
/// </summary>
/// <remarks>
/// The tree is at most three levels deep, so the walk needs no depth guard. The visitor holds no per-walk state; keep
/// derived classes free of mutable fields and pass state through <typeparamref name="TContext"/>.
/// </remarks>
/// <typeparam name="TContext">Immutable state threaded through the walk, passed unchanged to every part.</typeparam>
/// <typeparam name="TOutput">What each visit returns; by default the last part's result, or <see langword="default"/>.</typeparam>
public abstract class DefaultFlatKeyExpressionVisitor<TContext, TOutput> : IFlatKeyExpressionVisitor<TContext, TOutput>
{
    public virtual TOutput VisitCompositionKey(FlatCompositionKey key, TContext context)
    {
        ArgumentNullException.ThrowIfNull(key);
        TOutput result = Combine(Seed(context), key.Root.Accept(this, context));
        foreach (FlatSegment segment in key.Segments)
        {
            result = Combine(result, segment.Accept(this, context));
        }

        foreach (FlatSuffix suffix in key.Suffixes)
        {
            result = Combine(result, suffix.Accept(this, context));
        }

        return result;
    }

    public virtual TOutput VisitContextKey(FlatContextKey key, TContext context)
    {
        ArgumentNullException.ThrowIfNull(key);
        TOutput result = Combine(Seed(context), key.Field.Accept(this, context));
        foreach (FlatSuffix suffix in key.Suffixes)
        {
            result = Combine(result, suffix.Accept(this, context));
        }

        return result;
    }

    public virtual TOutput VisitSegment(FlatSegment segment, TContext context) => Seed(context);

    public virtual TOutput VisitSuffix(FlatSuffix suffix, TContext context) => Seed(context);

    public virtual TOutput VisitIdentifierList(FlatIdentifierList list, TContext context)
    {
        ArgumentNullException.ThrowIfNull(list);
        TOutput result = Seed(context);
        foreach (FlatIdentifierRow row in list.Rows)
        {
            result = Combine(result, row.Accept(this, context));
        }

        return result;
    }

    public virtual TOutput VisitIdentifierRow(FlatIdentifierRow row, TContext context) => Seed(context);

    /// <summary>The result of a part with nothing to report, and the start of every fold. Default <see langword="default"/>.</summary>
    protected virtual TOutput Seed(TContext context) => default!;

    /// <summary>Folds the next part's result into the result so far. Default: the next part's result.</summary>
    protected virtual TOutput Combine(TOutput aggregate, TOutput part) => part;
}
