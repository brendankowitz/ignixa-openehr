// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// The guard that keeps SQL which can refuse a stored value away from values the query may not see.
/// </summary>
/// <remarks>
/// <para>
/// A refusal is an error raised while a row is evaluated (<see cref="AqlUnsupportedValue"/>), and SQL Server may evaluate
/// a test, a sort key or a selected call before the joins that drop superseded, deleted and non-queryable rows. A value
/// in a version nobody can read would then refuse the query. So SQL that can raise is evaluated inside a <c>CASE</c>
/// that first tests the visibility of its row again. That order SQL Server does keep, and because the guard reads the
/// version's and the EHR's own columns, it cannot run before they are joined.
/// </para>
/// <para>
/// The joins still decide which rows match; the guard only repeats what they test, so it never changes a result. That
/// holds for the EHR too: every such query keeps its join on is_queryable in the status document, so a wrong
/// Ehr.IsQueryable could only hide rows here, never show one. In
/// WHERE it encloses a whole top-level condition, with every NOT, OR and EXISTS inside it, and a row it rejects makes
/// that condition UNKNOWN: no NOT is left outside to turn the rejection into a match.
/// </para>
/// </remarks>
internal sealed partial class AqlSqlCompiler
{
    /// <summary><paramref name="predicate"/>, guarded by the visibility of the rows it reads when it can raise.</summary>
    private string Guarded(ref LoweringState state, IEnumerable<string> variables, string predicate) =>
        AqlUnsupportedValue.CanRaise(predicate)
            ? GuardedBy(Visible(ref state, variables), predicate)
            : predicate;

    private static string GuardedBy(string visible, string predicate) =>
        $"(CASE WHEN {visible} THEN CASE WHEN {predicate} THEN 1 ELSE 0 END END = 1)";

    /// <summary>
    /// <paramref name="reference"/> as missing in a row the query may not see. Every refusal is conditional on the type
    /// of the value, so SQL over the result cannot raise there. For the uses outside WHERE that can refuse a value.
    /// </summary>
    private ValueRef GuardedValue(ref LoweringState state, AqlIdentifiedPath path, ValueRef reference)
    {
        string type = $"(CASE WHEN {Visible(ref state, [path.Variable])} THEN {reference.T} END)";
        if (!HasSubquery(type))
        {
            return reference with { T = type };
        }

        // SQL Server takes a column that a subquery computes in an aggregate or a grouping key, but not the subquery.
        string alias = NewAlias(ref state, "g");
        state = state with { Joins = state.Joins.Add($"CROSS APPLY (SELECT {type} AS t) AS {alias}") };
        return reference with { T = $"{alias}.t" };
    }

    /// <summary>True when <paramref name="sql"/> holds a subquery. Text of the query cannot look like one: it is in parameters.</summary>
    private static bool HasSubquery(string sql) => sql.Contains("(SELECT ", StringComparison.Ordinal);

    /// <summary>The names of the variables whose rows <paramref name="node"/> reads.</summary>
    private static ImmutableHashSet<string> VariablesOf(AqlNode node)
    {
        var names = ImmutableHashSet.CreateBuilder<string>(StringComparer.OrdinalIgnoreCase);
        node.Accept(VariableNames.Instance, names);
        return names.ToImmutable();
    }

    /// <summary>
    /// The complete visibility of the rows of <paramref name="variables"/>: a queryable EHR and, for each stored version
    /// they are read from, what its join requires of it. Ehr.IsQueryable is the latest EHR_STATUS's is_queryable. A
    /// subquery inside the guarded SQL reads other nodes of the same version, never another one, so this covers it too.
    /// </summary>
    private string Visible(ref LoweringState state, IEnumerable<string> variables)
    {
        List<string> tests = [$"{_ehr}.IsQueryable = 1"];
        foreach (string name in variables.Order(StringComparer.OrdinalIgnoreCase))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            Variable variable = Lookup(state, name);
            string test = variable.Kind switch
            {
                // An EHR path under ehr_status reads the same row.
                VariableKind.Ehr => $"{StatusOf(_status)} AND {_status}.IsLatest = 1",
                VariableKind.EhrStatus when variable.Alias == _status => $"{StatusOf(_status)} AND {_status}.IsLatest = 1",
                VariableKind.Folder => FolderOf(ref state, variable.Alias),
                VariableKind.EhrStatus => StatusOf(variable.Alias),
                VariableKind.Version when variable.HasContents => HasData(variable.Alias),
                _ => string.Empty,
            };
            foreach (string part in new[] { state.VisibleRows.GetValueOrDefault(variable.Alias, string.Empty), test })
            {
                if (part.Length > 0 && !tests.Contains(part))
                {
                    tests.Add(part);
                }
            }
        }

        return string.Join(" AND ", tests);
    }

    /// <summary>Records what makes the version row of <paramref name="alias"/> visible; empty when every version is.</summary>
    private static void AddVisibleRow(ref LoweringState state, string alias, string test) =>
        state = state with { VisibleRows = state.VisibleRows.Add(alias, test) };

    private sealed class VariableNames : DefaultAqlExpressionVisitor<ImmutableHashSet<string>.Builder, object?>
    {
        public static readonly VariableNames Instance = new();

        public override object? VisitIdentifiedPath(AqlIdentifiedPath node, ImmutableHashSet<string>.Builder context)
        {
            context.Add(node.Variable);
            return null;
        }
    }
}
