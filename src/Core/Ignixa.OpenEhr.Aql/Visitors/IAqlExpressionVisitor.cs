// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Visitors;

/// <summary>
/// Typed dispatch over the AQL syntax tree: <see cref="AqlNode.Accept{TContext, TOutput}"/> calls the one method named
/// for the node's own type. There is one method per concrete node type, so adding a node type is a compile error in
/// every implementer.
/// </summary>
/// <typeparam name="TContext">State threaded through the walk, handed to every call by the implementer.</typeparam>
/// <typeparam name="TOutput">What each visit returns.</typeparam>
public interface IAqlExpressionVisitor<in TContext, out TOutput>
{
    TOutput VisitQuery(AqlQuery node, TContext context);

    TOutput VisitSelect(AqlSelect node, TContext context);

    TOutput VisitTop(AqlTop node, TContext context);

    TOutput VisitColumn(AqlColumn node, TContext context);

    TOutput VisitClassExpression(AqlClassExpression node, TContext context);

    TOutput VisitContainmentAnd(AqlContainmentAnd node, TContext context);

    TOutput VisitContainmentOr(AqlContainmentOr node, TContext context);

    TOutput VisitEhrIdPredicate(AqlEhrIdPredicate node, TContext context);

    TOutput VisitAnd(AqlAnd node, TContext context);

    TOutput VisitOr(AqlOr node, TContext context);

    TOutput VisitNot(AqlNot node, TContext context);

    TOutput VisitExists(AqlExists node, TContext context);

    TOutput VisitComparison(AqlComparison node, TContext context);

    TOutput VisitFunctionComparison(AqlFunctionComparison node, TContext context);

    TOutput VisitLike(AqlLike node, TContext context);

    TOutput VisitMatches(AqlMatches node, TContext context);

    TOutput VisitMatchesUri(AqlMatchesUri node, TContext context);

    TOutput VisitMatchesTerminology(AqlMatchesTerminology node, TContext context);

    TOutput VisitIdentifiedPath(AqlIdentifiedPath node, TContext context);

    TOutput VisitFunctionCall(AqlFunctionCall node, TContext context);

    TOutput VisitAggregate(AqlAggregate node, TContext context);

    TOutput VisitNodeId(AqlNodeId node, TContext context);

    TOutput VisitParameter(AqlParameter node, TContext context);

    TOutput VisitBooleanLiteral(AqlBooleanLiteral node, TContext context);

    TOutput VisitIntegerLiteral(AqlIntegerLiteral node, TContext context);

    TOutput VisitRealLiteral(AqlRealLiteral node, TContext context);

    TOutput VisitStringLiteral(AqlStringLiteral node, TContext context);

    TOutput VisitNullLiteral(AqlNullLiteral node, TContext context);

    TOutput VisitPath(AqlPath node, TContext context);

    TOutput VisitPathSegment(AqlPathSegment node, TContext context);

    TOutput VisitPredicate(AqlPredicate node, TContext context);

    TOutput VisitPredicateComparison(AqlPredicateComparison node, TContext context);

    TOutput VisitOrderBy(AqlOrderBy node, TContext context);
}
