// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// Runs the default traversal unchanged and records what it does: each node type in visiting order, the context each
/// call received, and the deepest nesting of visit calls reached.
/// </summary>
internal sealed class TracingAqlVisitor : DefaultAqlExpressionVisitor<object, object?>
{
    private int _depth;

    public List<string> Visited { get; } = [];

    public List<object> Contexts { get; } = [];

    public int MaxDepth { get; private set; }

    public override object? VisitQuery(AqlQuery node, object context) => Trace(node, context, base.VisitQuery);

    public override object? VisitSelect(AqlSelect node, object context) => Trace(node, context, base.VisitSelect);

    public override object? VisitTop(AqlTop node, object context) => Trace(node, context, base.VisitTop);

    public override object? VisitColumn(AqlColumn node, object context) => Trace(node, context, base.VisitColumn);

    public override object? VisitClassExpression(AqlClassExpression node, object context) => Trace(node, context, base.VisitClassExpression);

    public override object? VisitContainmentAnd(AqlContainmentAnd node, object context) => Trace(node, context, base.VisitContainmentAnd);

    public override object? VisitContainmentOr(AqlContainmentOr node, object context) => Trace(node, context, base.VisitContainmentOr);

    public override object? VisitEhrIdPredicate(AqlEhrIdPredicate node, object context) => Trace(node, context, base.VisitEhrIdPredicate);

    public override object? VisitAnd(AqlAnd node, object context) => Trace(node, context, base.VisitAnd);

    public override object? VisitOr(AqlOr node, object context) => Trace(node, context, base.VisitOr);

    public override object? VisitNot(AqlNot node, object context) => Trace(node, context, base.VisitNot);

    public override object? VisitExists(AqlExists node, object context) => Trace(node, context, base.VisitExists);

    public override object? VisitComparison(AqlComparison node, object context) => Trace(node, context, base.VisitComparison);

    public override object? VisitFunctionComparison(AqlFunctionComparison node, object context) => Trace(node, context, base.VisitFunctionComparison);

    public override object? VisitLike(AqlLike node, object context) => Trace(node, context, base.VisitLike);

    public override object? VisitMatches(AqlMatches node, object context) => Trace(node, context, base.VisitMatches);

    public override object? VisitMatchesUri(AqlMatchesUri node, object context) => Trace(node, context, base.VisitMatchesUri);

    public override object? VisitMatchesTerminology(AqlMatchesTerminology node, object context) => Trace(node, context, base.VisitMatchesTerminology);

    public override object? VisitIdentifiedPath(AqlIdentifiedPath node, object context) => Trace(node, context, base.VisitIdentifiedPath);

    public override object? VisitFunctionCall(AqlFunctionCall node, object context) => Trace(node, context, base.VisitFunctionCall);

    public override object? VisitAggregate(AqlAggregate node, object context) => Trace(node, context, base.VisitAggregate);

    public override object? VisitNodeId(AqlNodeId node, object context) => Trace(node, context, base.VisitNodeId);

    public override object? VisitParameter(AqlParameter node, object context) => Trace(node, context, base.VisitParameter);

    public override object? VisitBooleanLiteral(AqlBooleanLiteral node, object context) => Trace(node, context, base.VisitBooleanLiteral);

    public override object? VisitIntegerLiteral(AqlIntegerLiteral node, object context) => Trace(node, context, base.VisitIntegerLiteral);

    public override object? VisitRealLiteral(AqlRealLiteral node, object context) => Trace(node, context, base.VisitRealLiteral);

    public override object? VisitStringLiteral(AqlStringLiteral node, object context) => Trace(node, context, base.VisitStringLiteral);

    public override object? VisitNullLiteral(AqlNullLiteral node, object context) => Trace(node, context, base.VisitNullLiteral);

    public override object? VisitPath(AqlPath node, object context) => Trace(node, context, base.VisitPath);

    public override object? VisitPathSegment(AqlPathSegment node, object context) => Trace(node, context, base.VisitPathSegment);

    public override object? VisitPredicate(AqlPredicate node, object context) => Trace(node, context, base.VisitPredicate);

    public override object? VisitPredicateComparison(AqlPredicateComparison node, object context) => Trace(node, context, base.VisitPredicateComparison);

    public override object? VisitOrderBy(AqlOrderBy node, object context) => Trace(node, context, base.VisitOrderBy);

    private object? Trace<TNode>(TNode node, object context, Func<TNode, object, object?> walk)
        where TNode : AqlNode
    {
        Visited.Add(typeof(TNode).Name);
        Contexts.Add(context);
        _depth++;
        MaxDepth = Math.Max(MaxDepth, _depth);
        try
        {
            return walk(node, context);
        }
        finally
        {
            _depth--;
        }
    }
}
