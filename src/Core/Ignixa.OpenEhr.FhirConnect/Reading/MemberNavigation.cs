// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.Abstractions;
using Ignixa.FhirPath.Evaluation;
using Ignixa.FhirPath.Expressions;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>Observes the evaluator's post-order node notifications, including its per-item predicate evaluations.
/// Never supplies elements to the evaluator. Each explicit focus is the result of that sub-expression in this
/// invocation, not the enclosing context's focus (which can still be the entire Bundle).</summary>
internal sealed class MemberNavigation(FhirSource source, SourceQuery query, SourceReadOrigin origin)
{
    private readonly Dictionary<Expression, Output> _outputs = new(ReferenceEqualityComparer.Instance);
    private HashSet<string>? _absentTypes;

    internal bool Complete { get; private set; } = true;

    // An absent member still declares the type on which a condition would read its targetAttribute.
    internal IReadOnlyList<string>? AbsentTypes => _absentTypes is null ? null : [.. _absentTypes];

    private readonly record struct Output(IReadOnlyList<IElement> Items, IReadOnlyList<string>? Definitions);

    internal void Observe(NodeEvaluationEntry entry)
    {
        source.Work.Charge(1 + entry.Results.Count);
        IReadOnlyList<string>? definitions = null;
        switch (entry.Expression)
        {
            case ChildExpression child:
                definitions = CheckMember(child, Input(child.Focus), child.ChildName);
                break;
            case PropertyAccessExpression property:
                definitions = CheckMember(property, Input(property.Focus), property.PropertyName);
                break;
            case ParenthesizedExpression group:
                definitions = _outputs[group.InnerExpression].Definitions;
                break;
            case FunctionCallExpression { FunctionName: "first" or "where" } call:
                var input = Input(call.Focus);
                definitions = input.Definitions;
                if (call is { FunctionName: "where", Arguments: [var criterion] } && input.Items.Count == 0)
                {
                    // There was no item on which to run the predicate. Its statically known members must still be
                    // valid for this to be evidence of absence (e.g. an absent optional CodeableConcept).
                    source.Work.Charge(query.NodeCount);
                    SourceQuery.Infer(criterion, null, null, definitions, Report);
                }

                break;
            case FunctionCallExpression { FunctionName: "as" or "ofType", Arguments: [IdentifierExpression type] } cast:
                definitions = type.Name is "Resource" or "DomainResource" ? Input(cast.Focus).Definitions : [type.Name];
                break;
        }

        _outputs[entry.Expression] = new(entry.Results, definitions);
        if (entry.Results.Count == 0)
        {
            RememberAbsentTypes(entry.Expression, definitions);
        }

        Output Input(Expression? focus) => focus is null ? new(entry.FocusElements, null) : _outputs[focus];
    }

    // No target after resolve(): absent data has an unknown type, but a failed branch has already been
    // reported and is not an input. An explicit cast still lets us check a suffix in either case.
    internal void CheckUnreached(Expression segment, bool resolutionFailed)
    {
        RememberAbsentTypes(segment, SourceQuery.Infer(segment, null, null, resolutionFailed ? [] : null, Report));
    }

    private void RememberAbsentTypes(Expression expression, IReadOnlyList<string>? definitions)
    {
        if (definitions is not null && ReferenceEquals(expression, query.Segments[^1]))
        {
            (_absentTypes ??= new(StringComparer.Ordinal)).UnionWith(definitions);
        }
    }

    private IReadOnlyList<string>? CheckMember(Expression step, Output input, string name)
    {
        if (input.Items.Count == 0)
        {
            source.Work.Charge(input.Definitions?.Count ?? 0);
            return SourceQuery.Children(input.Definitions, name, () => Report(step));
        }

        HashSet<string> selected = new(StringComparer.Ordinal);
        foreach (var item in input.Items)
        {
            source.Work.Charge(1);
            var definition = FhirSource.DefinitionOf(item);
            if (source.ChildTypes(definition, name) is { Count: > 0 } children)
            {
                selected.UnionWith(children);
            }
            else
            {
                Report(step);
            }
        }

        // These are declarations, not the types of candidates for a later first()/where(). In particular an
        // empty resource-valued member has no concrete type. A present item is always checked on its own type.
        return [.. selected];
    }

    private void Report(Expression step)
    {
        Complete = false;
        source.ReportUnknownMember(query, step, origin);
    }
}
