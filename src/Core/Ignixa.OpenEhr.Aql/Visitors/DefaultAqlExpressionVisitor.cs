// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Visitors;

/// <summary>
/// A visitor that walks the whole tree: each method visits the node's children in rendering order, passing the same
/// context, and returns <see langword="default"/>. Override only the nodes of interest; call the base method to keep
/// walking below an overridden node.
/// </summary>
/// <remarks>
/// <para>
/// The walk recurses, one stack frame set per level of the tree. Nesting in parsed queries is bounded by
/// <see cref="AqlParser.MaxNestingDepth"/>, so the walk is safe on anything the parser accepts. A tree built in code
/// can be arbitrarily deeper and is not guaranteed stack-safe: do not run this visitor on untrusted programmatic
/// trees, and use an iterative walk (as <see cref="AqlQuery.Features"/> does) where deep input is possible.
/// </para>
/// <para>A node shared in several places is visited once per place.</para>
/// </remarks>
/// <typeparam name="TContext">State threaded through the walk, passed unchanged to every child.</typeparam>
/// <typeparam name="TOutput">What each visit returns; the default walk returns <see langword="default"/>.</typeparam>
public abstract class DefaultAqlExpressionVisitor<TContext, TOutput> : IAqlExpressionVisitor<TContext, TOutput>
{
    public virtual TOutput VisitQuery(AqlQuery node, TContext context)
    {
        node.Select.Accept(this, context);
        node.From.Accept(this, context);
        node.Where?.Accept(this, context);
        VisitAll(node.OrderBy, context);
        return default!;
    }

    public virtual TOutput VisitSelect(AqlSelect node, TContext context)
    {
        node.Top?.Accept(this, context);
        VisitAll(node.Columns, context);
        return default!;
    }

    public virtual TOutput VisitTop(AqlTop node, TContext context) => default!;

    public virtual TOutput VisitColumn(AqlColumn node, TContext context)
    {
        ((AqlNode)node.Expression).Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitClassExpression(AqlClassExpression node, TContext context)
    {
        node.ArchetypeId?.Accept(this, context);
        node.EhrId?.Accept(this, context);
        node.StandardPredicate?.Accept(this, context);
        node.Contains?.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitContainmentAnd(AqlContainmentAnd node, TContext context)
    {
        VisitAll(node.Operands, context);
        return default!;
    }

    public virtual TOutput VisitContainmentOr(AqlContainmentOr node, TContext context)
    {
        VisitAll(node.Operands, context);
        return default!;
    }

    public virtual TOutput VisitEhrIdPredicate(AqlEhrIdPredicate node, TContext context)
    {
        node.Path.Accept(this, context);
        node.Value.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitAnd(AqlAnd node, TContext context)
    {
        VisitAll(node.Operands, context);
        return default!;
    }

    public virtual TOutput VisitOr(AqlOr node, TContext context)
    {
        VisitAll(node.Operands, context);
        return default!;
    }

    public virtual TOutput VisitNot(AqlNot node, TContext context)
    {
        node.Operand.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitExists(AqlExists node, TContext context)
    {
        node.Path.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitComparison(AqlComparison node, TContext context)
    {
        node.Left.Accept(this, context);
        node.Right.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitFunctionComparison(AqlFunctionComparison node, TContext context)
    {
        node.Left.Accept(this, context);
        node.Right.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitLike(AqlLike node, TContext context)
    {
        node.Left.Accept(this, context);
        node.Pattern.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitMatches(AqlMatches node, TContext context)
    {
        node.Left.Accept(this, context);
        VisitAll(node.Values, context);
        return default!;
    }

    public virtual TOutput VisitMatchesUri(AqlMatchesUri node, TContext context)
    {
        node.Left.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitMatchesTerminology(AqlMatchesTerminology node, TContext context)
    {
        node.Left.Accept(this, context);
        VisitAll(node.Values, context);
        return default!;
    }

    public virtual TOutput VisitIdentifiedPath(AqlIdentifiedPath node, TContext context)
    {
        node.Predicate?.Accept(this, context);
        node.Path?.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitFunctionCall(AqlFunctionCall node, TContext context)
    {
        VisitAll(node.Arguments, context);
        return default!;
    }

    public virtual TOutput VisitAggregate(AqlAggregate node, TContext context)
    {
        node.Argument?.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitNodeId(AqlNodeId node, TContext context) => default!;

    public virtual TOutput VisitParameter(AqlParameter node, TContext context) => default!;

    public virtual TOutput VisitBooleanLiteral(AqlBooleanLiteral node, TContext context) => default!;

    public virtual TOutput VisitIntegerLiteral(AqlIntegerLiteral node, TContext context) => default!;

    public virtual TOutput VisitRealLiteral(AqlRealLiteral node, TContext context) => default!;

    public virtual TOutput VisitStringLiteral(AqlStringLiteral node, TContext context) => default!;

    public virtual TOutput VisitNullLiteral(AqlNullLiteral node, TContext context) => default!;

    public virtual TOutput VisitPath(AqlPath node, TContext context)
    {
        VisitAll(node.Segments, context);
        return default!;
    }

    public virtual TOutput VisitPathSegment(AqlPathSegment node, TContext context)
    {
        node.Predicate?.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitPredicate(AqlPredicate node, TContext context)
    {
        node.ArchetypeNodeId?.Accept(this, context);
        node.NameValue?.Accept(this, context);
        VisitAll(node.Comparisons, context);
        return default!;
    }

    public virtual TOutput VisitPredicateComparison(AqlPredicateComparison node, TContext context)
    {
        node.Path.Accept(this, context);
        node.Value.Accept(this, context);
        return default!;
    }

    public virtual TOutput VisitOrderBy(AqlOrderBy node, TContext context)
    {
        node.Path.Accept(this, context);
        return default!;
    }

    private void VisitAll(IEnumerable<AqlNode> nodes, TContext context)
    {
        foreach (AqlNode node in nodes)
        {
            node.Accept(this, context);
        }
    }
}
