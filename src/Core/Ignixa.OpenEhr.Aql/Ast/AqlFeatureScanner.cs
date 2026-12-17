// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// Computes <see cref="AqlQuery.Features"/> through the typed visitor methods. It implements
/// <see cref="IAqlExpressionVisitor{TContext, TOutput}"/> directly rather than deriving from the default walk, so a
/// node type added later does not compile until the scan classifies it, and a feature can never go unreported.
/// Traversal uses an explicit stack, never recursion: each method records the node's own features and pushes its
/// children for <c>Drain</c> to dispatch, because a tree built in code is not bound by the parser's nesting limit and
/// a consumer may scan one before rejecting it on any other budget. FROM is scanned first so EHR variables are known
/// when paths are classified. A node's features do not depend on where it is reached from, so each node instance is
/// visited once: a tree built in code may share one subtree under many parents, and re-walking it per parent would
/// cost exponential time in the nesting depth.
/// <para>
/// Exception to ADR 2613 Amendment 1 rule (d): this visitor holds mutable state (the feature and EHR variable
/// builders, the visited set, the pending worklist and the class predicates). It is private and single-use: the
/// constructor is private, <see cref="Scan"/> creates one instance per call and discards it, and no instance is ever
/// shared, cached or exposed, so concurrent scans of the same tree cannot see each other's state. The mutable worklist
/// is what makes the walk stack-safe at any depth, and the visited set is what deduplicates shared subtrees.
/// </para>
/// </summary>
internal sealed class AqlFeatureScanner : IAqlExpressionVisitor<AqlFeatureScanner.ScanContext, object?>
{
    private readonly ImmutableHashSet<AqlFeature>.Builder _features = ImmutableHashSet.CreateBuilder<AqlFeature>();
    private readonly ImmutableHashSet<string>.Builder _ehrVariables = ImmutableHashSet.CreateBuilder<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<AqlNode> _visited = new HashSet<AqlNode>(ReferenceEqualityComparer.Instance);
    private readonly Stack<AqlNode> _pending = new Stack<AqlNode>();
    private readonly List<AqlPredicate> _classPredicates = new List<AqlPredicate>();

    private AqlFeatureScanner()
    {
    }

    /// <summary>The scan phase. Only FROM sees containment nodes; clauses see the EHR variables FROM declared.</summary>
    /// <param name="InFrom">Whether the scan is still in FROM.</param>
    /// <param name="EhrVariables">The variables FROM declared as EHR (case-insensitive); empty while in FROM.</param>
    internal sealed record ScanContext(bool InFrom, ImmutableHashSet<string> EhrVariables);

    public static ImmutableHashSet<AqlFeature> Scan(AqlQuery query)
    {
        AqlFeatureScanner scanner = new AqlFeatureScanner();
        scanner.ScanFrom(query.From);
        scanner.ScanClauses(query, new ScanContext(false, scanner._ehrVariables.ToImmutable()));
        return scanner._features.ToImmutable();
    }

    public object? VisitContainmentAnd(AqlContainmentAnd node, ScanContext context)
    {
        RequireFrom(node, context);
        _features.Add(AqlFeature.ContainmentAnd);
        PushAll(node.Operands);
        return null;
    }

    public object? VisitContainmentOr(AqlContainmentOr node, ScanContext context)
    {
        RequireFrom(node, context);
        _features.Add(AqlFeature.ContainmentOr);
        PushAll(node.Operands);
        return null;
    }

    public object? VisitClassExpression(AqlClassExpression node, ScanContext context)
    {
        RequireFrom(node, context);
        switch (node.RmType)
        {
            case "EHR" when node.Variable is not null:
                _ehrVariables.Add(node.Variable);
                break;
            case "VERSION":
                _features.Add(AqlFeature.Version);
                break;
            case "VERSIONED_OBJECT":
                _features.Add(AqlFeature.VersionedObject);
                break;
        }

        if (node.ArchetypeId is not null)
        {
            _features.Add(AqlFeature.ArchetypePredicate);
        }

        if (node.EhrId is not null)
        {
            _features.Add(AqlFeature.EhrIdPredicate);
        }

        if (node.StandardPredicate is not null)
        {
            _features.Add(node.RmType == "VERSION" ? AqlFeature.VersionPredicate : AqlFeature.ClassPredicate);

            // Held back: its paths are classified only once every EHR variable in FROM is known.
            _classPredicates.Add(node.StandardPredicate);
        }

        if (node.VersionSelector is { } selector)
        {
            _features.Add(selector == AqlVersionSelector.LatestVersion ? AqlFeature.LatestVersion : AqlFeature.AllVersions);
        }

        if (node.Contains is not null)
        {
            _features.Add(AqlFeature.Contains);
            _pending.Push(node.Contains);
        }

        return null;
    }

    public object? VisitAnd(AqlAnd node, ScanContext context)
    {
        _features.Add(AqlFeature.WhereAnd);
        PushAll(node.Operands);
        return null;
    }

    public object? VisitOr(AqlOr node, ScanContext context)
    {
        _features.Add(AqlFeature.WhereOr);
        PushAll(node.Operands);
        return null;
    }

    public object? VisitNot(AqlNot node, ScanContext context)
    {
        _features.Add(AqlFeature.WhereNot);
        _pending.Push(node.Operand);
        return null;
    }

    public object? VisitExists(AqlExists node, ScanContext context)
    {
        _features.Add(AqlFeature.Exists);
        _pending.Push(node.Path);
        return null;
    }

    public object? VisitComparison(AqlComparison node, ScanContext context)
    {
        _features.Add(node.Right is AqlIdentifiedPath ? AqlFeature.PathComparison : AqlFeature.Comparison);
        _pending.Push(node.Left);
        _pending.Push(node.Right);
        return null;
    }

    public object? VisitFunctionComparison(AqlFunctionComparison node, ScanContext context)
    {
        _features.Add(AqlFeature.FunctionComparison);
        _pending.Push(node.Left);
        _pending.Push(node.Right);
        return null;
    }

    public object? VisitLike(AqlLike node, ScanContext context)
    {
        _features.Add(AqlFeature.Like);
        _pending.Push(node.Left);
        _pending.Push(node.Pattern);
        return null;
    }

    public object? VisitMatches(AqlMatches node, ScanContext context)
    {
        _features.Add(AqlFeature.MatchesValues);
        _pending.Push(node.Left);
        PushAll(node.Values);
        return null;
    }

    public object? VisitMatchesUri(AqlMatchesUri node, ScanContext context)
    {
        _features.Add(AqlFeature.MatchesUri);
        _pending.Push(node.Left);
        return null;
    }

    public object? VisitMatchesTerminology(AqlMatchesTerminology node, ScanContext context)
    {
        _features.Add(AqlFeature.MatchesTerminology);
        _pending.Push(node.Left);
        PushAll(node.Values);
        return null;
    }

    public object? VisitFunctionCall(AqlFunctionCall node, ScanContext context)
    {
        _features.Add(Category(node.Function));
        PushAll(node.Arguments);
        return null;
    }

    public object? VisitIdentifiedPath(AqlIdentifiedPath node, ScanContext context)
    {
        if (IsEhrVariable(node, context))
        {
            _features.Add(node is { Predicate: null, Path: { } attributes } && attributes.IsPlainPath("ehr_id", "value")
                ? AqlFeature.EhrIdPath
                : AqlFeature.EhrMetadataPath);
        }

        if (node.Predicate is not null)
        {
            _pending.Push(node.Predicate);
        }

        if (node.Path is not null)
        {
            _pending.Push(node.Path);
        }

        return null;
    }

    public object? VisitPath(AqlPath node, ScanContext context)
    {
        PushAll(node.Segments);
        return null;
    }

    public object? VisitPathSegment(AqlPathSegment node, ScanContext context)
    {
        if (node.Predicate is not null)
        {
            _pending.Push(node.Predicate);
        }

        return null;
    }

    // A predicate's node id and name value are not scanned: they hold only node ids, strings and parameters, which
    // report nothing.
    public object? VisitPredicate(AqlPredicate node, ScanContext context)
    {
        PushAll(node.Comparisons);
        return null;
    }

    public object? VisitPredicateComparison(AqlPredicateComparison node, ScanContext context)
    {
        _pending.Push(node.Path);
        _pending.Push(node.Value);
        return null;
    }

    public object? VisitNullLiteral(AqlNullLiteral node, ScanContext context)
    {
        _features.Add(AqlFeature.NullLiteral);
        return null;
    }

    // These report no feature of their own: a literal or parameter used as a column is recorded by ScanClauses, and
    // one anywhere else is covered by its parent.
    public object? VisitBooleanLiteral(AqlBooleanLiteral node, ScanContext context) => null;

    public object? VisitIntegerLiteral(AqlIntegerLiteral node, ScanContext context) => null;

    public object? VisitRealLiteral(AqlRealLiteral node, ScanContext context) => null;

    public object? VisitStringLiteral(AqlStringLiteral node, ScanContext context) => null;

    public object? VisitParameter(AqlParameter node, ScanContext context) => null;

    // The query, SELECT, columns, aggregates and ORDER BY are read directly by ScanClauses, and node ids and EHR id
    // predicates are never reached from a scanned node. One reached anyway (only possible in a tree corrupted by
    // reflection) is refused, not skipped.
    public object? VisitQuery(AqlQuery node, ScanContext context) => throw Unclassified(node);

    public object? VisitSelect(AqlSelect node, ScanContext context) => throw Unclassified(node);

    public object? VisitTop(AqlTop node, ScanContext context) => throw Unclassified(node);

    public object? VisitColumn(AqlColumn node, ScanContext context) => throw Unclassified(node);

    public object? VisitAggregate(AqlAggregate node, ScanContext context) => throw Unclassified(node);

    public object? VisitOrderBy(AqlOrderBy node, ScanContext context) => throw Unclassified(node);

    public object? VisitNodeId(AqlNodeId node, ScanContext context) => throw Unclassified(node);

    public object? VisitEhrIdPredicate(AqlEhrIdPredicate node, ScanContext context) => throw Unclassified(node);

    private static AqlFeature Category(AqlFunction function) => function switch
    {
        AqlFunction.Length or AqlFunction.Contains or AqlFunction.Position or AqlFunction.Substring
            or AqlFunction.Concat or AqlFunction.ConcatWs => AqlFeature.StringFunction,
        AqlFunction.Abs or AqlFunction.Mod or AqlFunction.Ceil or AqlFunction.Floor or AqlFunction.Round => AqlFeature.NumericFunction,
        AqlFunction.CurrentDate or AqlFunction.CurrentTime or AqlFunction.CurrentDateTime
            or AqlFunction.Now or AqlFunction.CurrentTimezone => AqlFeature.TemporalFunction,
        AqlFunction.Terminology => AqlFeature.TerminologyFunction,
        _ => throw new ArgumentOutOfRangeException(nameof(function), function, "Unclassified function."),
    };

    private static AqlFeature Aggregate(AqlAggregate aggregate) => aggregate.Function switch
    {
        AqlAggregateFunction.Count when aggregate.Argument is null => AqlFeature.CountStar,
        AqlAggregateFunction.Count => aggregate.Distinct ? AqlFeature.CountDistinct : AqlFeature.CountPath,
        AqlAggregateFunction.Min => AqlFeature.Min,
        AqlAggregateFunction.Max => AqlFeature.Max,
        AqlAggregateFunction.Sum => AqlFeature.Sum,
        AqlAggregateFunction.Avg => AqlFeature.Avg,
        _ => throw new ArgumentOutOfRangeException(nameof(aggregate), aggregate.Function, "Unclassified aggregate function."),
    };

    private static InvalidOperationException Unclassified(AqlNode node) =>
        new InvalidOperationException($"The feature scan does not classify {node.GetType().Name}.");

    private static bool IsEhrVariable(AqlIdentifiedPath path, ScanContext context) => context.EhrVariables.Contains(path.Variable);

    private static void RequireFrom(AqlNode node, ScanContext context)
    {
        if (!context.InFrom)
        {
            throw Unclassified(node);
        }
    }

    private void ScanFrom(AqlClassExpression from)
    {
        _pending.Push(from);
        Drain(new ScanContext(true, ImmutableHashSet<string>.Empty));
    }

    private void ScanClauses(AqlQuery query, ScanContext context)
    {
        foreach (AqlPredicate predicate in _classPredicates)
        {
            _pending.Push(predicate);
        }

        AqlSelect select = query.Select;
        if (select.Distinct)
        {
            _features.Add(AqlFeature.SelectDistinct);
        }

        if (select.Top is not null)
        {
            _features.Add(AqlFeature.Top);
        }

        foreach (AqlColumn column in select.Columns)
        {
            if (column.Alias is not null)
            {
                _features.Add(AqlFeature.ColumnAlias);
            }

            switch (column.Expression)
            {
                case AqlIdentifiedPath path:
                    _features.Add(AqlFeature.PathColumn);
                    _pending.Push(path);
                    break;
                case AqlAggregate aggregate:
                    _features.Add(Aggregate(aggregate));

                    // COUNT(e) counts EHRs and reads no EHR attribute, so it is not an EHR metadata path. The argument
                    // is left unvisited, so the same instance used as an ordinary path elsewhere is still classified.
                    if (aggregate.Argument is { } argument
                        && !(aggregate.Function == AqlAggregateFunction.Count && argument is { Predicate: null, Path: null } && IsEhrVariable(argument, context)))
                    {
                        _pending.Push(argument);
                    }

                    break;
                case AqlFunctionCall call:
                    _features.Add(AqlFeature.FunctionColumn);
                    _pending.Push(call);
                    break;
                case AqlLiteral literal:
                    _features.Add(AqlFeature.LiteralColumn);
                    _pending.Push(literal);
                    break;
            }
        }

        if (query.Where is not null)
        {
            _pending.Push(query.Where);
        }

        foreach (AqlOrderBy item in query.OrderBy)
        {
            _features.Add(AqlFeature.OrderBy);
            _pending.Push(item.Path);
        }

        if (query.Limit is not null)
        {
            _features.Add(AqlFeature.Limit);
        }

        if (query.Offset is not null)
        {
            _features.Add(AqlFeature.Offset);
        }

        Drain(context);
    }

    private void Drain(ScanContext context)
    {
        while (_pending.TryPop(out AqlNode? node))
        {
            if (_visited.Add(node))
            {
                node.Accept(this, context);
            }
        }
    }

    private void PushAll(IEnumerable<AqlNode> nodes)
    {
        foreach (AqlNode node in nodes)
        {
            _pending.Push(node);
        }
    }
}
