// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Ast;

/// <summary>
/// Typed dispatch over the FLAT field language: each node's <c>Accept</c> calls the one method named for its own type.
/// There is one method per node type, so adding a node type is a compile error in every implementer.
/// </summary>
/// <typeparam name="TContext">Immutable state threaded through the walk; derive a new value rather than mutate it.</typeparam>
/// <typeparam name="TOutput">What each visit returns.</typeparam>
public interface IFlatKeyExpressionVisitor<in TContext, out TOutput>
{
    TOutput VisitCompositionKey(FlatCompositionKey key, TContext context);

    TOutput VisitContextKey(FlatContextKey key, TContext context);

    TOutput VisitSegment(FlatSegment segment, TContext context);

    TOutput VisitSuffix(FlatSuffix suffix, TContext context);

    TOutput VisitIdentifierList(FlatIdentifierList list, TContext context);

    TOutput VisitIdentifierRow(FlatIdentifierRow row, TContext context);
}
