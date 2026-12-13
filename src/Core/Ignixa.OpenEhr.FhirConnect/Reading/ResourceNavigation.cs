// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.FhirPath.Evaluation;
using Ignixa.FhirPath.Expressions;
using Ignixa.FhirPath.Visitors;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Binds the places where a segment needs the actual type of an inline resource. The evaluator still runs the
/// original navigation on a collection (in particular, first() is not applied separately to each resource).
/// Only results at a resource boundary are filtered, before the evaluator sees them as inputs to the suffix.
/// </summary>
internal sealed class ResourceNavigation(Func<Expression, Expression, IElement, bool> allows)
{
    private int _skipped;

    internal bool Complete => _skipped == 0;

    // The evaluator copies its context when entering a where; every copy must observe the same skipped branches.
    internal EvaluationContext CreateContext() => new ReadContext(this);

    private sealed record ReadContext(ResourceNavigation Navigation) : EvaluationContext;

    private bool Allows(Expression end, Expression boundary, IElement item)
    {
        if (allows(end, boundary, item))
        {
            return true;
        }

        _skipped++;
        return false;
    }

    internal static Expression? Bind(Expression? segment, IReadOnlySet<string> members) =>
        segment is null ? null : Bind(segment, segment, members, out _);

    private static Expression Bind(Expression step, Expression end, IReadOnlySet<string> members, out bool mayHoldResource)
    {
        mayHoldResource = false;
        if (step is BinaryExpression binary)
        {
            var left = Bind(binary.Left, binary.Left, members, out _);
            var right = Bind(binary.Right, binary.Right, members, out _);
            return left == binary.Left && right == binary.Right ? binary : new BinaryExpression(binary.Operator, left, right, binary.Location);
        }

        if (step is ParenthesizedExpression group)
        {
            var inner = Bind(group.InnerExpression, group.InnerExpression, members, out _);
            return inner == group.InnerExpression ? group : new ParenthesizedExpression(inner, group.Location);
        }

        var member = step switch { ChildExpression child => child.ChildName, PropertyAccessExpression property => property.PropertyName, _ => null };
        mayHoldResource = member is not null && members.Contains(member);
        if (SourceQuery.Focus(step) is not { } focus)
        {
            return step;
        }

        var bound = Bind(focus, end, members, out var resourceFocus);
        if (step is FunctionCallExpression { FunctionName: "first" or "as" or "ofType" })
        {
            // Check the resource actually selected, not a sibling rejected by a cast or beyond first().
            mayHoldResource = resourceFocus;
        }

        if (resourceFocus && (member is not null || step is FunctionCallExpression { FunctionName: "where" }))
        {
            bound = new Checked(bound, end, focus);
        }

        if (step is FunctionCallExpression { FunctionName: "where", Arguments: [var criterion] } where)
        {
            var predicate = Bind(criterion, criterion, members, out _);
            // A negation inside a criterion must not select its enclosing item on the strength of a skipped branch.
            return predicate == criterion ? SourceQuery.Rebuild(step, bound)
                : new FunctionCallExpression(bound, "where", [new Checked(predicate)], where.Location);
        }

        var rebuilt = SourceQuery.Rebuild(step, bound);
        return rebuilt != step && step is FunctionCallExpression { FunctionName: "empty" or "exists" or "is" }
            ? new Checked(rebuilt) : rebuilt;
    }

    // A runtime-only node, added after parsing/lowering. A boundary check removes only the invalid inputs;
    // a boolean computed by a predicate or aggregate on incomplete inputs is not evidence at all.
    private sealed class Checked(Expression inner, Expression? end = null, Expression? boundary = null) : Expression(inner.Location)
    {
        public override TOutput AcceptVisitor<TContext, TOutput>(IFhirPathExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
            visitor is FhirPathEvaluator evaluator && context is ReadContext read
                ? (TOutput)(object)Evaluate(evaluator, read)
                : throw new InvalidOperationException("Resource navigation requires a source read.");

        private IEnumerable<IElement> Evaluate(FhirPathEvaluator evaluator, ReadContext read)
        {
            var before = read.Navigation._skipped;
            var results = inner.AcceptVisitor(evaluator, read);
            foreach (var item in results)
            {
                if (end is not null ? read.Navigation.Allows(end, boundary!, item) : read.Navigation._skipped == before)
                {
                    yield return item;
                }
            }
        }
    }
}
