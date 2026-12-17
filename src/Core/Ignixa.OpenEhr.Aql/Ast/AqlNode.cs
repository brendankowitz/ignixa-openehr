// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// Base of every AST node. Nodes are immutable and validate their invariants on construction, so any
/// instance — parsed or built by a downstream rewrite — is structurally valid. The hierarchy is closed.
/// </summary>
public abstract class AqlNode
{
    private protected AqlNode(AqlPosition position)
    {
        Position = position;
    }

    /// <summary>Where the node starts in the query text, or <see cref="AqlPosition.None"/> when synthesized.</summary>
    public AqlPosition Position { get; }

    /// <summary>
    /// Calls the <paramref name="visitor"/> method for this node's own type and returns its result. The node does not
    /// walk its children; that is the visitor's choice (see <see cref="DefaultAqlExpressionVisitor{TContext, TOutput}"/>).
    /// </summary>
    public abstract TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context);
}
