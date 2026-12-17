// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// Computes <see cref="AqlQuery.Features"/>. Traversal uses an explicit stack, never recursion: a tree built in code
/// is not bound by the parser's nesting limit, and a consumer may scan one before rejecting it on any other budget.
/// FROM is scanned first so EHR variables are known when paths are classified. A node's features do not depend on
/// where it is reached from, so each node instance is visited once: a tree built in code may share one subtree under
/// many parents, and re-walking it per parent would cost exponential time in the nesting depth.
/// </summary>
internal sealed class AqlFeatureScanner
{
    private readonly ImmutableHashSet<AqlFeature>.Builder _features = ImmutableHashSet.CreateBuilder<AqlFeature>();
    private readonly HashSet<string> _ehrVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<AqlNode> _visited = new HashSet<AqlNode>(ReferenceEqualityComparer.Instance);
    private readonly Stack<AqlNode> _pending = new Stack<AqlNode>();

    private AqlFeatureScanner()
    {
    }

    public static ImmutableHashSet<AqlFeature> Scan(AqlQuery query)
    {
        AqlFeatureScanner scanner = new AqlFeatureScanner();
        scanner.ScanFrom(query.From);
        scanner.ScanClauses(query);
        return scanner._features.ToImmutable();
    }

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

    private void ScanFrom(AqlClassExpression from)
    {
        Stack<AqlContainment> pending = new Stack<AqlContainment>();
        pending.Push(from);
        while (pending.TryPop(out AqlContainment? containment))
        {
            if (!_visited.Add(containment))
            {
                continue;
            }

            switch (containment)
            {
                case AqlContainmentAnd and:
                    _features.Add(AqlFeature.ContainmentAnd);
                    PushAll(pending, and.Operands);
                    break;
                case AqlContainmentOr or:
                    _features.Add(AqlFeature.ContainmentOr);
                    PushAll(pending, or.Operands);
                    break;
                case AqlClassExpression type:
                    ScanClass(type);
                    if (type.Contains is not null)
                    {
                        _features.Add(AqlFeature.Contains);
                        pending.Push(type.Contains);
                    }

                    break;
            }
        }

        Drain();
    }

    private void ScanClass(AqlClassExpression type)
    {
        switch (type.RmType)
        {
            case "EHR" when type.Variable is not null:
                _ehrVariables.Add(type.Variable);
                break;
            case "VERSION":
                _features.Add(AqlFeature.Version);
                break;
            case "VERSIONED_OBJECT":
                _features.Add(AqlFeature.VersionedObject);
                break;
        }

        if (type.ArchetypeId is not null)
        {
            _features.Add(AqlFeature.ArchetypePredicate);
        }

        if (type.EhrId is not null)
        {
            _features.Add(AqlFeature.EhrIdPredicate);
        }

        if (type.StandardPredicate is not null)
        {
            _features.Add(type.RmType == "VERSION" ? AqlFeature.VersionPredicate : AqlFeature.ClassPredicate);
            _pending.Push(type.StandardPredicate);
        }

        if (type.VersionSelector is { } selector)
        {
            _features.Add(selector == AqlVersionSelector.LatestVersion ? AqlFeature.LatestVersion : AqlFeature.AllVersions);
        }
    }

    private void ScanClauses(AqlQuery query)
    {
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

                    // COUNT(e) counts EHRs and reads no EHR attribute, so it is not an EHR metadata path.
                    if (aggregate.Argument is { } argument
                        && !(aggregate.Function == AqlAggregateFunction.Count && argument is { Predicate: null, Path: null } && IsEhrVariable(argument)))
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

        Drain();
    }

    private void Drain()
    {
        while (_pending.TryPop(out AqlNode? node))
        {
            if (_visited.Add(node))
            {
                Visit(node);
            }
        }
    }

    private void Visit(AqlNode node)
    {
        switch (node)
        {
            case AqlAnd and:
                _features.Add(AqlFeature.WhereAnd);
                PushAll(_pending, and.Operands);
                break;
            case AqlOr or:
                _features.Add(AqlFeature.WhereOr);
                PushAll(_pending, or.Operands);
                break;
            case AqlNot not:
                _features.Add(AqlFeature.WhereNot);
                _pending.Push(not.Operand);
                break;
            case AqlExists exists:
                _features.Add(AqlFeature.Exists);
                _pending.Push(exists.Path);
                break;
            case AqlComparison comparison:
                _features.Add(comparison.Right is AqlIdentifiedPath ? AqlFeature.PathComparison : AqlFeature.Comparison);
                _pending.Push(comparison.Left);
                _pending.Push(comparison.Right);
                break;
            case AqlFunctionComparison comparison:
                _features.Add(AqlFeature.FunctionComparison);
                _pending.Push(comparison.Left);
                _pending.Push(comparison.Right);
                break;
            case AqlLike like:
                _features.Add(AqlFeature.Like);
                _pending.Push(like.Left);
                _pending.Push(like.Pattern);
                break;
            case AqlMatches matches:
                _features.Add(AqlFeature.MatchesValues);
                _pending.Push(matches.Left);
                PushAll(_pending, matches.Values);
                break;
            case AqlMatchesUri matchesUri:
                _features.Add(AqlFeature.MatchesUri);
                _pending.Push(matchesUri.Left);
                break;
            case AqlMatchesTerminology matchesTerminology:
                _features.Add(AqlFeature.MatchesTerminology);
                _pending.Push(matchesTerminology.Left);
                PushAll(_pending, matchesTerminology.Values);
                break;
            case AqlFunctionCall call:
                _features.Add(Category(call.Function));
                PushAll(_pending, call.Arguments);
                break;
            case AqlIdentifiedPath path:
                VisitIdentifiedPath(path);
                break;
            case AqlPath path:
                foreach (AqlPathSegment segment in path.Segments)
                {
                    if (segment.Predicate is not null)
                    {
                        _pending.Push(segment.Predicate);
                    }
                }

                break;
            case AqlPredicate predicate:
                foreach (AqlPredicateComparison comparison in predicate.Comparisons)
                {
                    _pending.Push(comparison.Path);
                    _pending.Push(comparison.Value);
                }

                break;
            case AqlNullLiteral:
                _features.Add(AqlFeature.NullLiteral);
                break;
            case AqlBooleanLiteral or AqlIntegerLiteral or AqlRealLiteral or AqlStringLiteral or AqlParameter:
                break;
            default:
                throw new InvalidOperationException($"The feature scan does not classify {node.GetType().Name}.");
        }
    }

    private void VisitIdentifiedPath(AqlIdentifiedPath path)
    {
        if (IsEhrVariable(path))
        {
            _features.Add(path is { Predicate: null, Path: { } attributes } && attributes.IsPlainPath("ehr_id", "value")
                ? AqlFeature.EhrIdPath
                : AqlFeature.EhrMetadataPath);
        }

        if (path.Predicate is not null)
        {
            _pending.Push(path.Predicate);
        }

        if (path.Path is not null)
        {
            _pending.Push(path.Path);
        }
    }

    private bool IsEhrVariable(AqlIdentifiedPath path) => _ehrVariables.Contains(path.Variable);

    private static void PushAll<T>(Stack<T> stack, IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            stack.Push(item);
        }
    }
}
