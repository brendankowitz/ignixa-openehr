// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// Implements the visitor interface directly, so a dispatch test sees exactly which method a node calls. Every method
/// returns its own name and remembers the node and context it received.
/// </summary>
internal sealed class RecordingAqlVisitor : IAqlExpressionVisitor<string, string>
{
    public AqlNode? Node { get; private set; }

    public string? Context { get; private set; }

    public string VisitQuery(AqlQuery node, string context) => Record(node, context);

    public string VisitSelect(AqlSelect node, string context) => Record(node, context);

    public string VisitTop(AqlTop node, string context) => Record(node, context);

    public string VisitColumn(AqlColumn node, string context) => Record(node, context);

    public string VisitClassExpression(AqlClassExpression node, string context) => Record(node, context);

    public string VisitContainmentAnd(AqlContainmentAnd node, string context) => Record(node, context);

    public string VisitContainmentOr(AqlContainmentOr node, string context) => Record(node, context);

    public string VisitEhrIdPredicate(AqlEhrIdPredicate node, string context) => Record(node, context);

    public string VisitAnd(AqlAnd node, string context) => Record(node, context);

    public string VisitOr(AqlOr node, string context) => Record(node, context);

    public string VisitNot(AqlNot node, string context) => Record(node, context);

    public string VisitExists(AqlExists node, string context) => Record(node, context);

    public string VisitComparison(AqlComparison node, string context) => Record(node, context);

    public string VisitFunctionComparison(AqlFunctionComparison node, string context) => Record(node, context);

    public string VisitLike(AqlLike node, string context) => Record(node, context);

    public string VisitMatches(AqlMatches node, string context) => Record(node, context);

    public string VisitMatchesUri(AqlMatchesUri node, string context) => Record(node, context);

    public string VisitMatchesTerminology(AqlMatchesTerminology node, string context) => Record(node, context);

    public string VisitIdentifiedPath(AqlIdentifiedPath node, string context) => Record(node, context);

    public string VisitFunctionCall(AqlFunctionCall node, string context) => Record(node, context);

    public string VisitAggregate(AqlAggregate node, string context) => Record(node, context);

    public string VisitNodeId(AqlNodeId node, string context) => Record(node, context);

    public string VisitParameter(AqlParameter node, string context) => Record(node, context);

    public string VisitBooleanLiteral(AqlBooleanLiteral node, string context) => Record(node, context);

    public string VisitIntegerLiteral(AqlIntegerLiteral node, string context) => Record(node, context);

    public string VisitRealLiteral(AqlRealLiteral node, string context) => Record(node, context);

    public string VisitStringLiteral(AqlStringLiteral node, string context) => Record(node, context);

    public string VisitNullLiteral(AqlNullLiteral node, string context) => Record(node, context);

    public string VisitPath(AqlPath node, string context) => Record(node, context);

    public string VisitPathSegment(AqlPathSegment node, string context) => Record(node, context);

    public string VisitPredicate(AqlPredicate node, string context) => Record(node, context);

    public string VisitPredicateComparison(AqlPredicateComparison node, string context) => Record(node, context);

    public string VisitOrderBy(AqlOrderBy node, string context) => Record(node, context);

    private string Record(AqlNode node, string context, [CallerMemberName] string method = "")
    {
        Node = node;
        Context = context;
        return method;
    }
}
