// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Bounds SQL lowering work before resolving paths, parameters or a connection.</summary>
internal sealed class AqlSqlShapeBudget(SqlServerAqlOptions options)
{
    // Lowering and AST diagnostic formatting still recurse. This ceiling is independent of the configurable widths.
    private const int MaxDepth = 24;

    // Calls nested inside calls. Each level adds a derived table to the statement.
    private const int MaxFunctionNesting = 8;

    // Terms SQL Server may copy beyond the emitted ones when it inlines let-bound arguments. Fixed: an eight-level chain
    // of CONCATs of up to seven arguments fits (1,976 of 2,048, tested), and the multiplying shapes (POSITION and
    // SUBSTRING alternated) stop at three levels. A chain ending in a much wider call can exceed it within the term budget.
    private const int MaxRepeatedTerms = 2048;

    private int _containmentLeft = options.MaxContainmentNodes;
    private int _joinsLeft = options.MaxJoinUnits;
    private int _termsLeft = options.MaxPredicateTerms;
    private int _projectedLeft = options.MaxProjectedPaths;
    private int _repeatedLeft = MaxRepeatedTerms;

    public void Check(AqlQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Spend(ref _projectedLeft, (long)query.Select.Columns.Length + query.OrderBy.Length, "projected paths");
        Walk<AqlContainment>(query.From, node => CheckContainment(node, cancellationToken), cancellationToken);

        foreach (AqlColumn column in query.Select.Columns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (column.Expression is AqlFunctionCall call)
            {
                CheckOperand(call, projected: true, cancellationToken);
                continue;
            }

            CheckPath(column.Expression switch
            {
                AqlIdentifiedPath path => path,
                AqlAggregate aggregate => aggregate.Argument,
                _ => null,
            }, cancellationToken);
        }

        foreach (AqlOrderBy order in query.OrderBy)
        {
            CheckPath(order.Path, cancellationToken);
        }

        if (query.Where is { } where)
        {
            Walk<AqlCondition>(where, condition => CheckCondition(condition, cancellationToken), cancellationToken);
        }
    }

    private IReadOnlyList<AqlContainment> CheckContainment(AqlContainment node, CancellationToken cancellationToken)
    {
        Spend(ref _containmentLeft, 1, "containment nodes");
        switch (node)
        {
            case AqlClassExpression expression:
                // Each class can introduce a node and its version (including inside EXISTS); reserving both avoids
                // binding names or working out which witnesses can reuse an anchored version.
                if (expression.RmType != "EHR")
                {
                    Spend(ref _joinsLeft, 2, "join work");
                }

                if (expression.ArchetypeId is not null || expression.EhrId is not null)
                {
                    Spend(ref _termsLeft, 1, "predicate terms");
                }

                // A class standard predicate is charged like a path predicate: a term per comparison and each step.
                if (expression.StandardPredicate is { } predicate)
                {
                    Walk<AqlNode>(predicate, part => CheckPathNode(part, uses: 1), cancellationToken);
                }

                return expression.Contains is { } child ? [child] : [];
            case AqlContainmentAnd and:
                return and.Operands;
            case AqlContainmentOr or:
                return or.Operands;
            default:
                return [];
        }
    }

    private IReadOnlyList<AqlCondition> CheckCondition(AqlCondition condition, CancellationToken cancellationToken)
    {
        Spend(ref _termsLeft, 1, "predicate terms");
        switch (condition)
        {
            case AqlAnd and:
                return and.Operands;
            case AqlOr or:
                return or.Operands;
            case AqlNot not:
                return [not.Operand];
            case AqlComparison comparison:
                CheckPath(comparison.Left, cancellationToken);
                CheckPath(comparison.Right as AqlIdentifiedPath, cancellationToken);
                break;
            case AqlExists exists:
                CheckPath(exists.Path, cancellationToken);
                break;
            case AqlLike like:
                CheckPath(like.Left, cancellationToken);
                break;
            case AqlMatches matches:
                Spend(ref _termsLeft, matches.Values.Length - 1, "predicate terms");
                CheckPath(matches.Left, cancellationToken, matches.Values.Length);
                break;
            case AqlFunctionComparison comparison:
                CheckOperand(comparison.Left, projected: false, cancellationToken);
                CheckOperand(comparison.Right, projected: false, cancellationToken);
                break;
        }

        return [];
    }

    /// <summary>
    /// Charges a call and every call nested in it: a predicate term for the call and each argument, nesting up to
    /// <see cref="MaxFunctionNesting"/>, and each path argument's steps as join work. A selected call's path arguments
    /// are also projected, so each spends a projected path.
    /// </summary>
    /// <remarks>
    /// The emitted SQL holds each argument once, but SQL Server may inline a let-bound argument at every place the
    /// body reads it, so a nested call is evaluated as often as the product of
    /// <see cref="AqlSqlCompiler.ArgumentReads"/> along its path from the outermost call. Each nested call spends its
    /// terms once per copy beyond the first against <see cref="MaxRepeatedTerms"/>. The outermost call counts as one
    /// copy: the five to eight times a DISTINCT outer query reuses its result (not the two or three of a plain
    /// selection) are a constant factor, left to the term budget and to the deployment's workload isolation.
    /// A CONCAT_WS separator is read between every pair of values, a factor no constant bounds, so it cannot be a call.
    /// </remarks>
    private void CheckOperand(AqlOperand operand, bool projected, CancellationToken cancellationToken) =>
        Walk<(AqlOperand Node, long Copies)>(
            (operand, 1),
            node =>
            {
                switch (node.Node)
                {
                    case AqlFunctionCall { Function: AqlFunction.ConcatWs, Arguments: [AqlFunctionCall, ..] }:
                        throw new AqlNotSupportedException(
                            AqlUnsupportedReason.Function,
                            "A CONCAT_WS separator must be a literal, a parameter or a path, not a function call: it is repeated "
                            + "between every pair of values. Pass the separator as a parameter instead.");
                    case AqlFunctionCall call:
                        Spend(ref _termsLeft, 1L + call.Arguments.Length, "predicate terms");
                        Spend(ref _repeatedLeft, (node.Copies - 1) * (1L + call.Arguments.Length), "repeated function terms");
                        return [.. call.Arguments.Select((argument, i) =>
                            (argument, node.Copies * AqlSqlCompiler.ArgumentReads(call, i)))];
                    case AqlIdentifiedPath path:
                        if (projected)
                        {
                            Spend(ref _projectedLeft, 1, "projected paths");
                        }

                        CheckPath(path, cancellationToken);
                        break;
                }

                return [];
            },
            cancellationToken,
            MaxFunctionNesting + 1,
            "function nesting");

    private void CheckPath(AqlIdentifiedPath? path, CancellationToken cancellationToken, int uses = 1)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (path is not null)
        {
            Walk<AqlNode>(path, node => CheckPathNode(node, uses), cancellationToken);
        }
    }

    private IReadOnlyList<AqlNode> CheckPathNode(AqlNode node, int uses)
    {
        switch (node)
        {
            case AqlIdentifiedPath identified when identified.Predicate is { } predicate && identified.Path is { } relative:
                return [predicate, relative];
            case AqlIdentifiedPath { Predicate: { } predicate }:
                return [predicate];
            case AqlIdentifiedPath { Path: { } relative }:
                return [relative];
            case AqlPath relative:
                // Charge every step, even if it is folded into a scalar APPLY, shares a join, or only does
                // RM/path-key work. MATCHES resolves its path once per value.
                Spend(ref _joinsLeft, (long)relative.Segments.Length * uses, "join work");
                return (IReadOnlyList<AqlPathSegment>)relative.Segments;
            case AqlPathSegment { Predicate: { } predicate }:
                return [predicate];
            case AqlPredicate predicate:
                // Even unsupported predicates can be rendered by path diagnostics, so bound their structure too.
                Spend(ref _termsLeft, (long)predicate.Comparisons.Length
                    + (predicate.ArchetypeNodeId is null ? 0 : 1)
                    + (predicate.NameValue is null ? 0 : 1), "predicate terms");
                return (IReadOnlyList<AqlPredicateComparison>)predicate.Comparisons;
            case AqlPredicateComparison comparison:
                return [comparison.Path];
            default:
                return [];
        }
    }

    // A node with children at level d is checked against maxDepth when frames.Count == d, so maxDepth - 1 levels of
    // parents pass.
    private static void Walk<T>(
        T root, Func<T, IReadOnlyList<T>> visit, CancellationToken cancellationToken, int maxDepth = MaxDepth, string budget = "nesting depth")
    {
        // Keep only a cursor per level. Even a wide direct-AST group is not copied or queued before it is charged.
        var frames = new Stack<(IReadOnlyList<T> Siblings, int Next)>();
        frames.Push(([root], 0));
        while (frames.TryPop(out (IReadOnlyList<T> Siblings, int Next) frame))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (frame.Next == frame.Siblings.Count)
            {
                continue;
            }

            frames.Push((frame.Siblings, frame.Next + 1));
            IReadOnlyList<T> children = visit(frame.Siblings[frame.Next]);
            if (children.Count > 0)
            {
                if (frames.Count >= maxDepth)
                {
                    throw Exceeded(budget);
                }

                frames.Push((children, 0));
            }
        }
    }

    private static void Spend(ref int remaining, long units, string budget)
    {
        if (units > remaining)
        {
            throw Exceeded(budget);
        }

        remaining -= (int)units;
    }

    private static AqlNotSupportedException Exceeded(string budget) =>
        new(AqlUnsupportedReason.Complexity, $"The AQL query exceeds the SQL shape budget for {budget}.");
}
