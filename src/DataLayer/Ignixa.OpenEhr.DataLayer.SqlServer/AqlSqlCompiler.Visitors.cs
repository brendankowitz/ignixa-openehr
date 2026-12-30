// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Data;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

internal sealed partial class AqlSqlCompiler
{
    private readonly ConditionVisitor _conditions;
    private readonly FunctionOperandVisitor _functionOperands;

    private readonly record struct Lowered<T>(T Result, LoweringState State);

    // The Core default walk discards child results. No SQL position may silently walk an
    // unsupported node or return a default state; each visitor opts into its own subset.
    private abstract class SqlVisitor<TContext, T> : DefaultAqlExpressionVisitor<TContext, Lowered<T>>
    {
        private static AqlNotSupportedException Unsupported(AqlNode node) =>
            new(AqlUnsupportedReason.Comparison, $"The operand {node} is not supported.");

        public override Lowered<T> VisitQuery(AqlQuery node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitSelect(AqlSelect node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitTop(AqlTop node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitColumn(AqlColumn node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitClassExpression(AqlClassExpression node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitContainmentAnd(AqlContainmentAnd node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitContainmentOr(AqlContainmentOr node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitEhrIdPredicate(AqlEhrIdPredicate node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitAnd(AqlAnd node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitOr(AqlOr node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitNot(AqlNot node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitExists(AqlExists node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitComparison(AqlComparison node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitFunctionComparison(AqlFunctionComparison node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitLike(AqlLike node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitMatches(AqlMatches node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitMatchesUri(AqlMatchesUri node, TContext context) =>
            throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, $"The condition {node} is not supported.");
        public override Lowered<T> VisitMatchesTerminology(AqlMatchesTerminology node, TContext context) =>
            throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, $"The condition {node} is not supported.");
        public override Lowered<T> VisitIdentifiedPath(AqlIdentifiedPath node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitFunctionCall(AqlFunctionCall node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitAggregate(AqlAggregate node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitNodeId(AqlNodeId node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitParameter(AqlParameter node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitBooleanLiteral(AqlBooleanLiteral node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitIntegerLiteral(AqlIntegerLiteral node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitRealLiteral(AqlRealLiteral node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitStringLiteral(AqlStringLiteral node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitNullLiteral(AqlNullLiteral node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitPath(AqlPath node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitPathSegment(AqlPathSegment node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitPredicate(AqlPredicate node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitPredicateComparison(AqlPredicateComparison node, TContext context) => throw Unsupported(node);
        public override Lowered<T> VisitOrderBy(AqlOrderBy node, TContext context) => throw Unsupported(node);
    }

    private sealed record Selection(
        AqlProjection Projection, ValueRef? Reference = null, string? Key = null, string? Path = null,
        string? Literal = null, ImmutableArray<string> Fragments = default);

    private sealed class ProjectionVisitor(AqlSqlCompiler compiler) : SqlVisitor<LoweringState, Selection>
    {
        public override Lowered<Selection> VisitAggregate(AqlAggregate node, LoweringState context)
        {
            List<string> fragments = [];
            AqlProjection projection = compiler.Aggregate(ref context, node, fragments);
            return new(new Selection(projection, Fragments: [.. fragments]), context);
        }

        public override Lowered<Selection> VisitIdentifiedPath(AqlIdentifiedPath node, LoweringState context)
        {
            ValueRef reference = compiler.Selected(ref context, node);
            AqlProjectionKind kind = reference.Shape == ValueShape.Object ? AqlProjectionKind.CanonicalObject : AqlProjectionKind.Scalar;
            return new(new Selection(new AqlProjection(kind, string.Empty),
                reference, PathKey(node), node.Path is null ? null : "/" + node.Path), context);
        }

        public override Lowered<Selection> VisitFunctionCall(AqlFunctionCall node, LoweringState context)
        {
            ValueRef reference = compiler.FunctionColumn(ref context, node);
            return new(new Selection(new AqlProjection(AqlProjectionKind.Scalar, string.Empty), reference), context);
        }

        public override Lowered<Selection> VisitStringLiteral(AqlStringLiteral node, LoweringState context) =>
            Literal(Text(ref context, node.Value), context);

        public override Lowered<Selection> VisitIntegerLiteral(AqlIntegerLiteral node, LoweringState context) =>
            Literal(AddParameter(ref context, SqlDbType.BigInt, (long)node.Value), context);

        public override Lowered<Selection> VisitRealLiteral(AqlRealLiteral node, LoweringState context) =>
            Literal(Decimal(ref context, ((AqlScalar.NumberValue)AqlScalar.FromLiteral(node)).Value), context);

        public override Lowered<Selection> VisitBooleanLiteral(AqlBooleanLiteral node, LoweringState context) =>
            Literal(Bit(ref context, node.Value), context);

        public override Lowered<Selection> VisitNullLiteral(AqlNullLiteral node, LoweringState context) =>
            Literal(AddParameter(ref context, SqlDbType.NVarChar, DBNull.Value), context);

        private static Lowered<Selection> Literal(string parameter, LoweringState state) =>
            new(new Selection(new AqlProjection(AqlProjectionKind.Literal, string.Empty), Literal: parameter), state);
    }

    private sealed class ConditionVisitor(AqlSqlCompiler compiler) : SqlVisitor<LoweringState, string>
    {
        public override Lowered<string> VisitAnd(AqlAnd node, LoweringState context)
        {
            // Only NOT-free operands of a conjunction enter with a shared witness.
            string sql = context.Leaf is null
                ? compiler.Conjunction(ref context, node)
                : "(" + string.Join(" AND ", compiler.Conditions(ref context, node.Operands)) + ")";
            return new(sql, context);
        }

        public override Lowered<string> VisitOr(AqlOr node, LoweringState context) =>
            new("(" + string.Join(" OR ", compiler.Conditions(ref context, node.Operands)) + ")", context);

        public override Lowered<string> VisitNot(AqlNot node, LoweringState context) =>
            new("(NOT " + compiler.Condition(ref context, node.Operand) + ")", context);

        public override Lowered<string> VisitExists(AqlExists node, LoweringState context) =>
            Leaf(context, node.Path, compiler.Exists);

        public override Lowered<string> VisitComparison(AqlComparison node, LoweringState context) =>
            Leaf(context, node, Comparison);

        private string Comparison(ref LoweringState state, AqlComparison node) =>
            compiler.Comparison(ref state, node.Left, node.Operator, node.Right, AqlFeature.Comparison);

        public override Lowered<string> VisitFunctionComparison(AqlFunctionComparison node, LoweringState context) =>
            Leaf(context, node, compiler.FunctionComparison);

        public override Lowered<string> VisitLike(AqlLike node, LoweringState context) =>
            Leaf(context, node, compiler.Like);

        public override Lowered<string> VisitMatches(AqlMatches node, LoweringState context) =>
            Leaf(context, node, compiler.Matches);

        private delegate string LeafTest<TNode>(ref LoweringState state, TNode node);

        private Lowered<string> Leaf<TNode>(LoweringState state, TNode node, LeafTest<TNode> test)
        {
            if (state.Leaf is not null)
            {
                return new(test(ref state, node), state);
            }

            // An independent leaf exports allocations and claims, never its local joins.
            LoweringState nested = state with { Leaf = new LeafScope(), Trace = new OperandTrace() };
            string text = test(ref nested, node);
            state = nested with { Leaf = state.Leaf, Trace = state.Trace.Claim(nested.Trace.Keys) };
            return new(compiler.Witnessed(ref state, nested.Leaf!, nested.Trace.Aliases, text), state);
        }
    }
}
