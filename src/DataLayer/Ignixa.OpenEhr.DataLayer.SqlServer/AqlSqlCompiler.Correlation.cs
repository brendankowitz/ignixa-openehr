// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Which occurrence of a repeated element (an event, an item) the tests of an AND apply to.
/// </summary>
/// <remarks>
/// <para>
/// A WHERE path that nothing selects is an existential: "some occurrence satisfies this". Two such tests ANDed
/// together on the same repeated element, such as a systolic and a diastolic test on the events of one blood pressure,
/// must be satisfied by the same occurrence; separate existentials would let a systolic from one reading and a
/// diastolic from another qualify an observation that no reading qualifies.
/// </para>
/// <para>
/// So the NOT-free operands of an AND are compiled in one shared scope, where equal chains are one alias. Operands
/// that share a repeated chain are one component and become one <c>EXISTS</c> over the joins they touch; operands that
/// share none stay independent. A chain that is projected is not in the scope: the row already fixes its occurrence.
/// </para>
/// <para>
/// A NOT cannot be placed in a component without choosing a meaning: <c>a AND NOT b</c> over one repeated element could
/// mean "an occurrence that is a and not b" or "some occurrence is a and no occurrence is b", and the two differ. An
/// operand that contains a NOT therefore keeps its own scope, and one that shares a repeated chain with a sibling is
/// refused as ambiguous. <c>NOT (a AND b)</c> as a whole is not ambiguous and is supported.
/// </para>
/// </remarks>
internal sealed partial class AqlSqlCompiler
{
    /// <param name="state">The lowering state.</param>
    /// <param name="and">The conjunction.</param>
    /// <param name="guard">Whether it is the whole WHERE, whose parts are each guarded; see <see cref="Guarded"/>.</param>
    private string Conjunction(ref LoweringState state, AqlAnd and, bool guard = false)
    {
        var scope = new LeafScope();
        List<(string Text, OperandTrace Trace)> positive = [];
        List<(string Text, OperandTrace Trace)> negated = [];
        foreach (AqlCondition operand in AndOperands(and))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            bool independent = ContainsNot(operand);
            LoweringState nested = state with { Leaf = independent ? null : scope, Trace = new OperandTrace() };
            string text = Condition(ref nested, operand);
            nested = nested with { Trace = nested.Trace with { Variables = VariablesOf(operand) } };
            if (independent)
            {
                negated.Add((text, nested.Trace));
            }
            else
            {
                positive.Add((text, nested.Trace));
                scope = nested.Leaf!;
            }

            // Keep allocations and global joins, but not this operand's local bindings or trace.
            state = nested with { Leaf = state.Leaf, Trace = state.Trace };
        }

        var claimed = new HashSet<string>(positive.SelectMany(p => p.Trace.Keys), StringComparer.Ordinal);
        foreach ((_, OperandTrace trace) in negated)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (trace.Keys.Overlaps(claimed))
            {
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Negation,
                    "An AND combines a condition containing NOT with another condition on the same repeated element (for example the events of an observation); "
                    + "whether they test the same occurrence or independent ones is ambiguous. Selecting the element's path binds both to one occurrence.");
            }

            claimed.UnionWith(trace.Keys);
        }

        state = state with { Trace = state.Trace.Claim(claimed) };
        List<string> parts = [];
        foreach (var (aliases, variables, texts) in Components(state, positive))
        {
            string part = Witnessed(ref state, scope, aliases, string.Join(" AND ", texts));
            parts.Add(guard ? Guarded(ref state, variables, part) : part);
        }

        foreach ((string text, OperandTrace trace) in negated)
        {
            parts.Add(guard ? Guarded(ref state, trace.Variables, text) : text);
        }

        return "(" + string.Join(" AND ", parts) + ")";
    }

    /// <summary>Groups operands that share a repeated chain; an operand that shares none is a component of its own.</summary>
    private List<(HashSet<string> Aliases, ImmutableHashSet<string> Variables, List<string> Texts)> Components(LoweringState state, List<(string Text, OperandTrace Trace)> operands)
    {
        List<(HashSet<string> Aliases, HashSet<string> Repeated, ImmutableHashSet<string> Variables, List<string> Texts)> components = [];
        foreach ((string text, OperandTrace trace) in operands)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var aliases = new HashSet<string>(trace.Aliases, StringComparer.Ordinal);
            var repeated = new HashSet<string>(trace.Aliases.Where(state.Repeated.Contains), StringComparer.Ordinal);
            ImmutableHashSet<string> variables = trace.Variables;
            List<string> texts = [text];
            for (int i = components.Count - 1; i >= 0; i--)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                if (components[i].Repeated.Overlaps(repeated))
                {
                    aliases.UnionWith(components[i].Aliases);
                    repeated.UnionWith(components[i].Repeated);
                    variables = variables.Union(components[i].Variables);
                    texts.InsertRange(0, components[i].Texts);
                    components.RemoveAt(i);
                }
            }

            components.Add((aliases, repeated, variables, texts));
        }

        return [.. components.Select(c => (c.Aliases, c.Variables, c.Texts))];
    }

    private List<string> Conditions(ref LoweringState state, ImmutableArray<AqlCondition> operands)
    {
        List<string> parts = [];
        foreach (AqlCondition operand in operands)
        {
            parts.Add(Condition(ref state, operand));
        }

        return parts;
    }

    private static IEnumerable<AqlCondition> AndOperands(AqlAnd and) =>
        and.Operands.SelectMany(o => o is AqlAnd inner ? AndOperands(inner) : [o]);

    private bool ContainsNot(AqlCondition condition)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return condition switch
        {
            AqlNot => true,
            AqlAnd and => and.Operands.Any(ContainsNot),
            AqlOr or => or.Operands.Any(ContainsNot),
            _ => false,
        };
    }

    private static string LogicalOf(LoweringState state, string alias) => state.Logical.GetValueOrDefault(alias, alias);

    /// <summary>Records that the current condition needs <paramref name="alias"/>, and tests its occurrence if it is repeated.</summary>
    private static void Touch(ref LoweringState state, string alias)
    {
        OperandTrace trace = state.Trace;
        state = state with
        {
            Trace = trace with
            {
                Aliases = trace.Aliases.Add(alias),
                Keys = state.Repeated.Contains(alias) ? trace.Keys.Add(LogicalOf(state, alias)) : trace.Keys,
            },
        };
    }
}
