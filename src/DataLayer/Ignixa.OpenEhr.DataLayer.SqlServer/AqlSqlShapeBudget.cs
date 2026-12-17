// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Bounds SQL lowering work before resolving paths, parameters or a connection.</summary>
internal sealed class AqlSqlShapeBudget(SqlServerAqlOptions options)
{
    // Lowering and AST diagnostic formatting still recurse. This ceiling is independent of the configurable widths.
    private const int MaxDepth = 24;

    private int _containmentLeft = options.MaxContainmentNodes;
    private int _joinsLeft = options.MaxJoinUnits;
    private int _termsLeft = options.MaxPredicateTerms;

    public void Check(AqlQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int projected = options.MaxProjectedPaths;
        Spend(ref projected, (long)query.Select.Columns.Length + query.OrderBy.Length, "projected paths");
        Walk<AqlContainment>(query.From, node => CheckContainment(node, cancellationToken), cancellationToken);

        foreach (AqlColumn column in query.Select.Columns)
        {
            cancellationToken.ThrowIfCancellationRequested();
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
        }

        return [];
    }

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

    private static void Walk<T>(T root, Func<T, IReadOnlyList<T>> visit, CancellationToken cancellationToken)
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
                if (frames.Count >= MaxDepth)
                {
                    throw Exceeded("nesting depth");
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
        new($"The AQL query exceeds the SQL shape budget for {budget}.");
}
