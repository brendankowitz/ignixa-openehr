// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Rm;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Compiles a parsed AQL query into one SQL Server statement over <c>dbo.Ehr</c>, <c>dbo.VersionedObject</c>,
/// <c>dbo.ObjectVersion</c>, <c>dbo.Node</c> and, for a proven population count, numeric path facts.
/// </summary>
/// <remarks>
/// <para>
/// No text from the query is ever a SQL token. The statement is built from fixed fragments and generated aliases;
/// attribute names, archetype ids, literals and parameter values are bound parameters. Every table alias is bound
/// to <c>@tenantId</c>.
/// </para>
/// <para>
/// Semantics (decision p19-aql-semantics): a named containment variable outside OR is one joined node alias, an
/// anonymous class expression is an <c>EXISTS</c> witness, and OR is a semijoin that exports no variables. A
/// predicated path step is a left-joined node, shared by every use of the same variable and step prefix, so repeated
/// elements such as events are one row each and values from one event stay together; a missing optional is null. Only
/// queryable EHRs are visible, and of their compositions only the latest live version, unless a containing VERSION
/// selects otherwise: <c>[ALL_VERSIONS]</c> or a predicate on the version's own metadata ranges over every stored
/// version, tombstones included, while the data under it comes from that same version only. An abstract class
/// expression matches any concrete type of its family. An EHR_STATUS or a FOLDER is not shredded into nodes, so it is
/// read from its version row: under EHR the current status row that gates queryability, or the latest live directory,
/// and under VERSION that version's own row. Comparisons are two-valued and typed by
/// the operand: a comparison is true only when the stored value has the operand's JSON type, so <c>NOT</c>
/// includes absent values and values of another type, while <c>!=</c> needs a present value of the operand's type.
/// Numbers compare as exact <c>decimal(38,18)</c>, text by UTF-16 code unit, and an instant only against a
/// DV_DATE_TIME with a complete offset; ORDER BY and MIN/MAX use the same orders (a DV_DATE_TIME chronologically,
/// keeping its stored text) and refuse, per stored value, what they cannot apply exactly. Missing sorts first.
/// </para>
/// <para>
/// Only paths that are projected (selected, aggregated or ordered on) join their node chain into the main row
/// source, so only they multiply rows and give a row one occurrence of a repeated element such as an event. A WHERE
/// condition (a comparison, <c>LIKE</c>, <c>EXISTS</c> or <c>MATCHES</c> over one path) is instead a correlated
/// <c>EXISTS</c> over its own chain: it asks whether some occurrence satisfies it, and <c>NOT</c> asks whether none
/// does. A condition whose chain is also projected reuses the projected chain, so it tests the occurrence the row
/// shows. NOT-free conditions ANDed together that reach the same repeated element, and that nothing projects, share one
/// <c>EXISTS</c> and so one occurrence; see <see cref="AqlSqlCompiler"/>'s correlation notes.
/// </para>
/// <para>
/// Paths are typed against the RM before they run (<see cref="AqlRmPathType"/>), and a path or an AND that has no
/// single meaning is refused with a named reason rather than answered with NULL or a guess. A whole RM object can be
/// selected, counted and tested for existence, as the canonical JSON its version stored; it is never compared, ordered
/// on, made distinct or otherwise aggregated, because its JSON text is not its value. A structured value that is not a
/// LOCATABLE, such as a DV_QUANTITY, has the same uses, and is also made distinct by its stored JSON; ORDER BY one sorts
/// by the scalar the RM orders its type by (<see cref="AqlRmPathType.OrderScalar"/>) and is refused when it has none.
/// ORDER BY a path that only the stored value types (<see cref="AqlRmPathType.IsAmbiguous"/>) sorts its primitives, and is
/// refused when the query matches an object or array there, whichever rows it returns; see <see cref="HoldsStructured"/>. A
/// repeated attribute is not selected at all.
/// </para>
/// </remarks>
internal sealed partial class AqlSqlCompiler
{
    private const string Bin2 = "Latin1_General_100_BIN2";
    private const int MaxParameters = 2000;
    private const int MaxLikePatternCodeUnits = 8000 / sizeof(char); // SQL LIKE has an 8,000-byte pattern limit.
    private const string NumberText = "decimal(38, 18)";
    private const string NoOwnerType = "CAST(NULL AS nvarchar(50))";
    private const string EhrIdSupport = "ehr_id/value only supports = and != against a string or a GUID.";

    /// <summary>The EHR_STATUS document scalars, beyond its version uid, that are read straight from its JSON.</summary>
    private static readonly string[][] StatusScalars =
    [
        ["name", "value"],
        ["archetype_node_id"],
        ["is_modifiable"],
        ["is_queryable"],
        ["subject", "external_ref", "namespace"],
        ["subject", "external_ref", "type"],
        ["subject", "external_ref", "id", "value"],
        ["subject", "external_ref", "id", "scheme"],
    ];

    private readonly AqlQuery _query;
    private readonly ImmutableDictionary<string, object?> _arguments;
    private readonly CancellationToken _cancellationToken;
    private readonly DateTimeOffset _now;

    /// <summary>The EHR row every query ranges over.</summary>
    private readonly string _ehr;

    /// <summary>
    /// The EHR's current EHR_STATUS version, joined by every query because it gates whether the EHR is queryable at
    /// all; a root or EHR-contained EHR_STATUS variable reads this row.
    /// </summary>
    private readonly string _status;

    // Each pass advances a local reference to a new value. Never capture that reference in a deferred query:
    // SQL aliases and parameter names are allocated in evaluation order, including inside nested witnesses.
    private sealed record LoweringState
    {
        public int AliasCounter { get; init; }
        public ImmutableList<ParameterSpec> Parameters { get; init; } = [];
        public ImmutableList<string> Joins { get; init; } = [];
        public ImmutableList<string> Where { get; init; } = [];
        public ImmutableList<string> OrderNodes { get; init; } = [];
        public ImmutableDictionary<string, Variable> Variables { get; init; } = ImmutableDictionary.Create<string, Variable>(StringComparer.OrdinalIgnoreCase);
        public ImmutableDictionary<string, string> Chains { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);
        public ImmutableDictionary<string, string> ProjectedRepeatedChildren { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);
        public ImmutableDictionary<string, ValueRef> Scalars { get; init; } = ImmutableDictionary.Create<string, ValueRef>(StringComparer.Ordinal);
        public ImmutableHashSet<string> Repeated { get; init; } = ImmutableHashSet.Create<string>(StringComparer.Ordinal);
        public ImmutableDictionary<string, string> Logical { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);

        /// <summary>What makes the version row that each FROM alias reads visible; see <see cref="Visible"/>.</summary>
        public ImmutableDictionary<string, string> VisibleRows { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);
        public LeafScope? Leaf { get; init; }
        public OperandTrace Trace { get; init; } = new();

        // Only a GUID bound on the root narrows every row source. See InScope.
        public string? EhrIdParameter { get; init; }
    }

    private AqlSqlCompiler(
        AqlQuery query, IReadOnlyDictionary<string, object?> arguments, DateTimeOffset now,
        string ehr, string status, CancellationToken cancellationToken)
    {
        _query = query;
        var bindings = ImmutableDictionary.CreateBuilder<string, object?>(StringComparer.Ordinal);
        query.Accept(new ArgumentSnapshot(arguments, cancellationToken), bindings);
        _arguments = bindings.ToImmutable();
        _cancellationToken = cancellationToken;

        // Read once, to the millisecond AQL date-times carry, so every temporal call in the query agrees.
        _now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        _ehr = ehr;
        _status = status;
        _conditions = new ConditionVisitor(this);
        _functionOperands = new FunctionOperandVisitor(this);
    }

    /// <summary>
    /// Compiles <paramref name="query"/> for <paramref name="tenantId"/>, windowing non-aggregate rows to
    /// <paramref name="skip"/> and <paramref name="take"/>.
    /// </summary>
    /// <exception cref="AqlNotSupportedException">The query is outside the supported subset.</exception>
    public static CompiledAqlQuery Compile(
        AqlQuery query, IReadOnlyDictionary<string, object?> arguments, int tenantId, long skip, long take,
        SqlServerAqlOptions? options = null, CancellationToken cancellationToken = default) =>
        Compile(query, arguments, tenantId, skip, take, jsonOnly: false, options, cancellationToken);

    // Same-build JSON control for parity and benchmark runs, not a server option.
    internal static CompiledAqlQuery Compile(
        AqlQuery query, IReadOnlyDictionary<string, object?> arguments, int tenantId, long skip, long take,
        bool jsonOnly, SqlServerAqlOptions? options = null, CancellationToken cancellationToken = default) =>
        CompileAt(query, arguments, tenantId, skip, take, jsonOnly, now: null, options, cancellationToken);

    internal static CompiledAqlQuery CompileAt(
        AqlQuery query, IReadOnlyDictionary<string, object?> arguments, int tenantId, long skip, long take,
        bool jsonOnly, DateTimeOffset? now, SqlServerAqlOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AqlFeature[] unsupported = [.. query.Features.Where(feature => !Supports(feature)).Order()];
        cancellationToken.ThrowIfCancellationRequested();
        if (unsupported.Length > 0)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Feature, $"Unsupported SQL Server AQL features: {string.Join(", ", unsupported)}.", unsupported[0])
            {
                IsFeaturePublic = true,
            };
        }

        new AqlSqlShapeBudget(options ?? new SqlServerAqlOptions()).Check(query, cancellationToken);
        var state = new LoweringState { Parameters = [new ParameterSpec("@tenantId", SqlDbType.Int, tenantId)] };
        string ehr = NewAlias(ref state, "e");
        string status = NewAlias(ref state, "s");
        var compiler = new AqlSqlCompiler(query, arguments, now ?? DateTimeOffset.Now, ehr, status, cancellationToken);
        state = compiler.Bind(state);
        CompiledAqlQuery compiled = compiler.Assemble(state, skip, take, jsonOnly ? null : compiler.NumericPopulation(state));
        cancellationToken.ThrowIfCancellationRequested();
        return compiled;
    }

    // This is a capability allowlist, not a promise that every combination passes SQL admission.
    private static bool Supports(AqlFeature feature) => feature is
        AqlFeature.SelectDistinct or AqlFeature.Top or AqlFeature.ColumnAlias or AqlFeature.PathColumn
        or AqlFeature.LiteralColumn or AqlFeature.NullLiteral
        or AqlFeature.CountStar or AqlFeature.CountPath or AqlFeature.CountDistinct or AqlFeature.Min or AqlFeature.Max
        or AqlFeature.Sum or AqlFeature.Avg
        or AqlFeature.Contains or AqlFeature.ContainmentAnd or AqlFeature.ContainmentOr
        or AqlFeature.ArchetypePredicate or AqlFeature.EhrIdPredicate or AqlFeature.EhrIdPath
        or AqlFeature.WhereAnd or AqlFeature.WhereOr or AqlFeature.WhereNot or AqlFeature.Exists
        or AqlFeature.Comparison or AqlFeature.Like or AqlFeature.MatchesValues
        or AqlFeature.OrderBy or AqlFeature.Limit or AqlFeature.Offset
        or AqlFeature.Version or AqlFeature.VersionedObject or AqlFeature.LatestVersion or AqlFeature.AllVersions
        or AqlFeature.VersionPredicate or AqlFeature.ClassPredicate or AqlFeature.EhrMetadataPath
        or AqlFeature.StringFunction or AqlFeature.NumericFunction or AqlFeature.TemporalFunction
        or AqlFeature.FunctionColumn or AqlFeature.FunctionComparison;

    private static string Symbol(AqlComparisonOperator op) => op switch
    {
        AqlComparisonOperator.Equal => "=",
        AqlComparisonOperator.NotEqual => "<>",
        AqlComparisonOperator.GreaterThan => ">",
        AqlComparisonOperator.GreaterThanOrEqual => ">=",
        AqlComparisonOperator.LessThan => "<",
        AqlComparisonOperator.LessThanOrEqual => "<=",
        _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, "The comparison operator is not supported."),
    };

    private LoweringState Bind(LoweringState state)
    {
        AqlClassExpression from = _query.From;
        bool ehrRoot = from.RmType == "EHR";
        AqlContainment? top = ehrRoot ? from.Contains : from;
        if (ehrRoot && from.Variable is { } ehrVariable)
        {
            AddVariable(ref state, ehrVariable, new Variable(_ehr, VariableKind.Ehr, InsideOr: false, Type: null));
        }

        // A root other than EHR stands where the EHR's contents would: it is contained by an implicit EHR.
        Declare(ref state, top, inOr: false, parent: VariableKind.Ehr);
        state = state with { Where = state.Where.Add($"{_ehr}.TenantId = @tenantId") };
        if (ehrRoot && from.EhrId is { } ehrPredicate)
        {
            string predicate = EhrIdPredicate(ref state, ehrPredicate);
            state = state with { Where = state.Where.Add(predicate) };
        }

        BindChildren(ref state, top, anchor: null, chain: [], owner: null);
        JoinProjectedChains(ref state);
        if (_query.Where is { } where)
        {
            string predicate = where is AqlAnd and
                ? Conjunction(ref state, and, guard: true)
                : Guarded(ref state, VariablesOf(where), Condition(ref state, where));
            state = state with { Where = state.Where.Add(predicate) };
        }

        return state;
    }

    // ----- Containment ---------------------------------------------------------------------------------------

    private void Declare(ref LoweringState state, AqlContainment? containment, bool inOr, VariableKind parent)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        switch (containment)
        {
            case AqlClassExpression x:
                (VariableKind kind, AqlRmPathType? type) = ValidateClass(x, parent);
                if (x.Variable is { } name)
                {
                    string alias = kind switch
                    {
                        VariableKind.Version => NewAlias(ref state, "v"),
                        VariableKind.VersionedObject => NewAlias(ref state, "o"),

                        // Under EHR it is the current status the FROM clause already joins; under VERSION, that version's row.
                        VariableKind.EhrStatus when parent == VariableKind.Ehr => _status,
                        VariableKind.EhrStatus or VariableKind.Folder => NewAlias(ref state, "h"),
                        _ => NewAlias(ref state, "n"),
                    };
                    AddVariable(ref state, name, new Variable(alias, kind, inOr, type));
                }

                Declare(ref state, x.Contains, inOr, kind);
                break;
            case AqlContainmentAnd and:
                foreach (AqlContainment operand in and.Operands)
                {
                    Declare(ref state, operand, inOr, parent);
                }

                break;
            case AqlContainmentOr or:
                foreach (AqlContainment operand in or.Operands)
                {
                    Declare(ref state, operand, inOr: true, parent);
                }

                break;
        }
    }

    /// <summary>
    /// Variable names are case-insensitive; a second declaration would silently rebind the first to another alias, so
    /// it is rejected here, before any path resolves, whatever produced the AST.
    /// </summary>
    private static void AddVariable(ref LoweringState state, string name, Variable variable)
    {
        if (state.Variables.ContainsKey(name))
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Containment,
                $"The variable '{name}' is declared more than once (names are case-insensitive); each containment variable needs a distinct name.");
        }

        state = state with { Variables = state.Variables.Add(name, variable) };
    }

    /// <summary>
    /// Classifies one class expression by what contains it and refuses a shape the lowering cannot bind: VERSIONED_OBJECT
    /// directly under EHR, VERSION directly under EHR or VERSIONED_OBJECT, and stored nodes elsewhere.
    /// </summary>
    private static (VariableKind Kind, AqlRmPathType? Type) ValidateClass(AqlClassExpression x, VariableKind parent)
    {
        if (x.EhrId is not null)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, $"An ehr_id predicate is only supported on EHR, not on {x.RmType}.");
        }

        switch (x.RmType)
        {
            case "VERSIONED_OBJECT":
                if (parent != VariableKind.Ehr)
                {
                    throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, "A VERSIONED_OBJECT may only be contained directly by EHR, not by another class expression.");
                }

                return x.ArchetypeId is null
                    ? (VariableKind.VersionedObject, null)
                    : throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, "A VERSIONED_OBJECT has no archetype, so an archetype id predicate on it is not supported.");
            case "VERSION":
                if (parent is not (VariableKind.Ehr or VariableKind.VersionedObject))
                {
                    throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, "A VERSION may only be contained directly by EHR or VERSIONED_OBJECT, not by another class expression.");
                }

                return x.ArchetypeId is null
                    ? (VariableKind.Version, null)
                    : throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, "A VERSION has no archetype, so an archetype id predicate on it is not supported.");
            case "EHR_STATUS":
                return ValidateDocument(x, "An EHR_STATUS", VariableKind.EhrStatus, parent);
            case "FOLDER":
                return ValidateDocument(x, "A FOLDER", VariableKind.Folder, parent);
        }

        if (parent == VariableKind.VersionedObject)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, $"A VERSIONED_OBJECT may only contain VERSION, not {x.RmType}.");
        }

        if (!RmTypeRegistry.TryGet(x.RmType, out RmTypeInfo? type))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, $"The RM type {x.RmType} is not known.");
        }

        if (!type.Conforms("LOCATABLE"))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, $"{x.RmType} is not stored as queryable nodes, so it cannot be contained.");
        }

        // Here the family would include the EHR_STATUS and FOLDER, which have no node rows, and silently miss them.
        if (x.RmType == "LOCATABLE" && parent is VariableKind.Ehr or VariableKind.Version)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Containment,
                "LOCATABLE may not be contained directly by EHR or VERSION, because an EHR_STATUS or a FOLDER is not stored as queryable nodes; name a narrower type.");
        }

        if (x.RmType == "COMPOSITION" && parent is not (VariableKind.Ehr or VariableKind.Version))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, "A COMPOSITION may only be contained directly by EHR or VERSION, not by another class expression.");
        }

        return (VariableKind.Node, type.IsAbstract
            ? AqlRmPathType.Of([.. StoredFamily(x.RmType).Select(RmTypeRegistry.Get)])
            : AqlRmPathType.Of(type));
    }

    /// <summary>
    /// The concrete types <c>dbo.Node.RmType</c> can hold for the abstract <paramref name="rmType"/>, as the generic
    /// names the shredder stores, in a fixed order so equal queries give equal statements.
    /// </summary>
    private static IEnumerable<string> StoredFamily(string rmType) =>
        RmTypeRegistry.All
            .Where(t => !t.IsAbstract && t.Conforms(rmType) && t.Conforms("LOCATABLE") && t.RmGenericName is not ("EHR_STATUS" or "FOLDER"))
            .Select(t => t.RmGenericName)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// An EHR_STATUS or a FOLDER is a version row, not shredded nodes: it may stand under EHR (the current one) or
    /// VERSION (that version's own) and can neither carry a predicate nor contain anything.
    /// </summary>
    private static (VariableKind Kind, AqlRmPathType? Type) ValidateDocument(AqlClassExpression x, string named, VariableKind kind, VariableKind parent)
    {
        if (parent is not (VariableKind.Ehr or VariableKind.Version))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, $"{named} may only be contained directly by EHR or VERSION, not by another class expression.");
        }

        if (x.ArchetypeId is not null)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, $"An archetype id predicate on {x.RmType} is not lowered to SQL.");
        }

        if (x.StandardPredicate is not null)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, $"A predicate on {x.RmType} is not lowered to SQL; filter its scalars in WHERE instead.");
        }

        return x.Contains is null
            ? (kind, null)
            : throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, $"{named} contains nothing stored as queryable nodes, so CONTAINS under it is not supported.");
    }

    private IEnumerable<AqlContainment> Flatten(AqlContainment? containment)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        switch (containment)
        {
            case null:
                yield break;
            case AqlContainmentAnd and:
                foreach (AqlContainment operand in and.Operands)
                {
                    foreach (AqlContainment inner in Flatten(operand))
                    {
                        yield return inner;
                    }
                }

                break;
            default:
                yield return containment;
                break;
        }
    }

    /// <summary>True when the subtree declares a variable that stays bound, that is, one outside every OR.</summary>
    private bool HasNamed(AqlContainment? containment)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return containment switch
        {
            AqlClassExpression x => x.Variable is not null || HasNamed(x.Contains),
            AqlContainmentAnd and => and.Operands.Any(HasNamed),
            _ => false,
        };
    }

    /// <summary>
    /// Binds the class expressions under one container. <paramref name="anchor"/> is the containing node, if any;
    /// <paramref name="owner"/> is the containing VERSION or VERSIONED_OBJECT, whose own rows the children must belong
    /// to instead of the EHR's latest live versions.
    /// </summary>
    private void BindChildren(ref LoweringState state, AqlContainment? containment, string? anchor, IReadOnlyList<Witness> chain, string? owner)
    {
        foreach (AqlContainment child in Flatten(containment))
        {
            if (!HasNamed(child))
            {
                string predicate = Subtree(ref state, child, anchor, owner);
                state = state with { Where = state.Where.Add(predicate) };
                continue;
            }

            var x = (AqlClassExpression)child;
            if (x.RmType == "EHR_STATUS")
            {
                BindStatus(ref state, x, owner);
                continue;
            }

            if (x.RmType == "FOLDER")
            {
                // Named, like an EHR_STATUS. An EHR has at most one directory, so the join adds no rows and no order key.
                string folder = state.Variables[x.Variable!].Alias;
                string join = $"INNER JOIN dbo.ObjectVersion AS {folder} ON {FolderRow(ref state, folder, owner)}";
                state = state with { Joins = state.Joins.Add(join) };
                AddVisibleRow(ref state, folder, owner is null ? $"{folder}.IsLatest = 1" : state.VisibleRows[owner]);
                continue;
            }

            if (x.RmType is "VERSION" or "VERSIONED_OBJECT")
            {
                // Each contained row belongs to exactly one version and one object, so joining an anonymous one
                // instead of testing it adds no rows.
                BindVersion(ref state, x, owner);
                continue;
            }

            if (x.Variable is not null)
            {
                BindNamed(ref state, x, anchor, chain, owner);
                continue;
            }

            // An anonymous class expression above a named one is a witness that must contain it.
            string witness = NewAlias(ref state, "w");
            List<string> extras = [];
            List<AqlContainment> children = [.. Flatten(x.Contains)];
            AqlContainment[] bearing = [.. children.Where(c => HasNamed(c))];
            if (bearing.Length > 1)
            {
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Containment,
                    $"An anonymous {x.RmType} that contains several named variables is not supported: each variable would need its own {x.RmType} witness. Name the {x.RmType}.");
            }

            foreach (AqlContainment other in children.Where(c => !HasNamed(c)))
            {
                extras.Add(Subtree(ref state, other, witness, owner: null));
            }

            BindChildren(ref state, bearing[0], anchor, [.. chain, new Witness(witness, x, [.. extras])], owner);
        }
    }

    private void BindNamed(ref LoweringState state, AqlClassExpression x, string? anchor, IReadOnlyList<Witness> chain, string? owner)
    {
        string alias = state.Variables[x.Variable!].Alias;
        state = state with { OrderNodes = state.OrderNodes.Add(NodeKey(alias)) };
        List<string> on = [Match(ref state, alias, x)];
        if (anchor is not null)
        {
            on.Add(SameVersionAs(state, alias, anchor));
        }
        else if (owner is not null)
        {
            // The containing VERSION already chose the version; reapplying latest-live here would drop history.
            on.Add(SameVersionAs(state, alias, owner));
        }
        else
        {
            on.Add($"{InScope(state, alias)} AND {alias}.EhrId = {_ehr}.EhrId");
        }

        if (chain.Count == 0)
        {
            if (anchor is not null)
            {
                on.Add(ContainedIn(alias, anchor));
            }
        }
        else
        {
            on.Add(WitnessChain(ref state, chain, 0, anchor, alias));
        }

        state = state with { Joins = state.Joins.Add($"INNER JOIN dbo.Node AS {alias} ON {string.Join(" AND ", on)}") };
        string? version = owner;
        if (anchor is null && owner is null)
        {
            version = NewAlias(ref state, "v");
            state = state with { Joins = state.Joins.Add($"INNER JOIN dbo.ObjectVersion AS {version} ON {LatestLive(state, version, alias)}") };
        }

        // A contained node is in the version of the node or VERSION that contains it. The latest version of a deleted
        // composition is its tombstone, which has no nodes, so a node of a latest version is never deleted. Testing
        // DataJson too would make the plan carry the document: a filtered SUM took twice as long.
        AddVisibleRow(ref state, alias, (anchor ?? owner) is { } container ? state.VisibleRows[container] : $"{version}.IsLatest = 1");

        if (x.RmType == "COMPOSITION")
        {
            // A whole composition is its version's document, so it is read from the row that chose the version.
            state = state with { Variables = state.Variables.SetItem(x.Variable!, state.Variables[x.Variable!] with { Version = version }) };
        }

        BindChildren(ref state, x.Contains, alias, [], owner: null);
    }

    /// <summary>
    /// Joins a VERSION or VERSIONED_OBJECT row, named or a witness over named contents, and binds its contents to it.
    /// </summary>
    private void BindVersion(ref LoweringState state, AqlClassExpression x, string? owner)
    {
        bool isVersion = x.RmType == "VERSION";
        string alias = x.Variable is { } name ? state.Variables[name].Alias : NewAlias(ref state, isVersion ? "v" : "o");
        state = state with { OrderNodes = state.OrderNodes.Add(isVersion ? $"{alias}.EhrId, {alias}.ObjectUid, {alias}.TrunkVersion" : $"{alias}.EhrId, {alias}.ObjectUid") };
        (string row, string visible) = VersionRow(ref state, x, alias, owner);
        state = state with { Joins = state.Joins.Add($"INNER JOIN {VersionTable(x)} AS {alias} ON {row}") };
        AddVisibleRow(ref state, alias, visible);
        if (isVersion && x.Contains is not null && x.Variable is { } named)
        {
            state = state with { Variables = state.Variables.SetItem(named, state.Variables[named] with { HasContents = true }) };
        }

        BindChildren(ref state, x.Contains, anchor: null, chain: [], owner: alias);
    }

    /// <summary>
    /// Joins a named EHR_STATUS. Under EHR it is the current status row the FROM clause already joins; under a VERSION
    /// it is that version's own row, so a historical status keeps its own identity and content while the EHR stays
    /// gated by its current status. A version row is unique, so the join adds no rows and no order key.
    /// </summary>
    private void BindStatus(ref LoweringState state, AqlClassExpression x, string? owner)
    {
        if (owner is null)
        {
            return;
        }

        // Named, as it contains nothing that could make an anonymous one bear a name; only a VERSION may own it.
        string alias = state.Variables[x.Variable!].Alias;
        state = state with { Joins = state.Joins.Add($"INNER JOIN dbo.ObjectVersion AS {alias} ON {SameVersionAs(state, alias, owner)} AND {StatusOf(alias)}") };
        AddVisibleRow(ref state, alias, state.VisibleRows[owner]);
    }

    /// <summary>The version row <paramref name="version"/> is not a tombstone.</summary>
    private static string HasData(string version) => $"{version}.DataJson IS NOT NULL";

    /// <summary>The version row <paramref name="version"/> is a version of the EHR's status, not a tombstone.</summary>
    private string StatusOf(string version) => $"{version}.ObjectUid = {_ehr}.EhrStatusUid AND {version}.DataJson IS NOT NULL";

    /// <summary>The row of a FOLDER: the EHR's latest live directory, or the directory version <paramref name="owner"/> is.</summary>
    private string FolderRow(ref LoweringState state, string alias, string? owner)
    {
        string row = owner is null
            ? $"{InScope(state, alias)} AND {alias}.EhrId = {_ehr}.EhrId AND {alias}.IsLatest = 1"
            : SameVersionAs(state, alias, owner);
        return $"{row} AND {FolderOf(ref state, alias)}";
    }

    /// <summary>
    /// The version row <paramref name="version"/> is a version of a directory, not a tombstone. The kind is a literal,
    /// not a parameter, so the filtered directory index can answer it.
    /// </summary>
    private static string FolderOf(ref LoweringState state, string version)
    {
        string alias = NewAlias(ref state, "o");
        return $"{version}.DataJson IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.VersionedObject AS {alias} WHERE {InScope(state, alias)} "
            + $"AND {alias}.EhrId = {version}.EhrId AND {alias}.ObjectUid = {version}.ObjectUid AND {alias}.Kind = 3)";
    }

    private string ExistsFolder(ref LoweringState state)
    {
        string alias = NewAlias(ref state, "h");
        return $"EXISTS (SELECT 1 FROM dbo.ObjectVersion AS {alias} WHERE {FolderRow(ref state, alias, owner: null)})";
    }

    private static string NodeKey(string alias) => $"{alias}.EhrId, {alias}.ObjectUid, {alias}.TrunkVersion, {alias}.Ordinal";

    private static string VersionTable(AqlClassExpression x) => x.RmType == "VERSION" ? "dbo.ObjectVersion" : "dbo.VersionedObject";

    /// <summary>Without a selector the latest version is meant, unless the version's own metadata picks among them.</summary>
    private static bool SelectsLatest(AqlClassExpression x) =>
        x.VersionSelector is AqlVersionSelector.LatestVersion || (x.VersionSelector is null && x.StandardPredicate is null);

    /// <summary>
    /// The rows of one VERSION or VERSIONED_OBJECT: the tenant's, under the EHR or the containing object, and for a
    /// VERSION those its selector and own-metadata predicate choose. A tombstone is a version too; it only has no
    /// data for a contained class to match. Also returns the part of it that makes the row visible, for the guard.
    /// </summary>
    private (string Row, string Visible) VersionRow(ref LoweringState state, AqlClassExpression x, string alias, string? owner)
    {
        List<string> parts = [InScope(state, alias)];
        List<string> visible = owner is null ? [] : [state.VisibleRows.GetValueOrDefault(owner, string.Empty)];
        VariableKind kind;
        if (x.RmType == "VERSION")
        {
            kind = VariableKind.Version;
            parts.Add(owner is null
                ? $"{alias}.EhrId = {_ehr}.EhrId"
                : $"{alias}.EhrId = {owner}.EhrId AND {alias}.ObjectUid = {owner}.ObjectUid");

            switch (x.VersionSelector)
            {
                case AqlVersionSelector.LatestVersion or null when SelectsLatest(x):
                    parts.Add($"{alias}.IsLatest = 1");
                    visible.Add($"{alias}.IsLatest = 1");
                    break;
                case AqlVersionSelector.AllVersions:
                case null:
                    break;
                default:
                    // A selector added to the AST later must not silently select every version (M1-F11).
                    throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, $"The version selector {x.VersionSelector} on VERSION is not lowered to SQL.");
            }
        }
        else
        {
            // AqlClassExpression admits a version selector only on VERSION.
            kind = VariableKind.VersionedObject;
            parts.Add($"{alias}.EhrId = {_ehr}.EhrId");
        }

        if (x.StandardPredicate is { } predicate)
        {
            var tests = new List<string>(predicate.Comparisons.Length);
            foreach (AqlPredicateComparison comparison in predicate.Comparisons)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                tests.Add(MetadataTest(ref state, kind, alias, comparison));
            }

            // A guard is repeated, by every condition, sort key and aggregate too, so it holds only the short tests of a
            // stored column, such as the uid, wherever they stand in the predicate. For the others the plan alone keeps
            // the versions that they reject out (F256).
            string[] picks = [.. tests.Where(test => !AqlUnsupportedValue.CanRaise(test) && !HasSubquery(test))];
            visible.AddRange(picks);
            string chosen = string.Join(" AND ", [$"{_ehr}.IsQueryable = 1", .. parts, .. picks])
                + (kind == VariableKind.Version && x.Contains is not null ? $" AND {HasData(alias)}" : string.Empty);
            parts.AddRange(tests.Select(test => AqlUnsupportedValue.CanRaise(test) ? GuardedBy(chosen, test) : test));
        }

        return (string.Join(" AND ", parts), string.Join(" AND ", visible.Where(test => test.Length > 0)));
    }

    private string WitnessChain(ref LoweringState state, IReadOnlyList<Witness> chain, int index, string? anchor, string final)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        Witness witness = chain[index];
        string? container = index == 0 ? anchor : chain[index - 1].Alias;
        List<string> parts = [SameVersionAs(state, witness.Alias, final), Match(ref state, witness.Alias, witness.Expression)];
        if (container is not null)
        {
            parts.Add(ContainedIn(witness.Alias, container));
        }

        parts.AddRange(witness.Extras);
        parts.Add(index + 1 < chain.Count
            ? WitnessChain(ref state, chain, index + 1, anchor, final)
            : ContainedIn(final, witness.Alias));
        return $"EXISTS (SELECT 1 FROM dbo.Node AS {witness.Alias} WHERE {string.Join(" AND ", parts)})";
    }

    private string Subtree(ref LoweringState state, AqlContainment containment, string? anchor, string? owner)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return containment switch
        {
            // Every EHR the FROM clause admits has a current, queryable status, so an anonymous one under EHR always holds.
            AqlClassExpression { RmType: "EHR_STATUS" } when owner is null => "1 = 1",
            AqlClassExpression { RmType: "EHR_STATUS" } => $"({StatusOf(owner)})",
            AqlClassExpression { RmType: "FOLDER" } when owner is null => ExistsFolder(ref state),
            AqlClassExpression { RmType: "FOLDER" } => $"({FolderOf(ref state, owner)})",
            AqlClassExpression { RmType: "VERSION" or "VERSIONED_OBJECT" } x => ExistsVersion(ref state, x, owner),
            AqlClassExpression x => ExistsClass(ref state, x, anchor, owner),
            AqlContainmentAnd and => "(" + string.Join(" AND ", Subtrees(ref state, and.Operands, anchor, owner)) + ")",
            AqlContainmentOr or => "(" + string.Join(" OR ", Subtrees(ref state, or.Operands, anchor, owner)) + ")",
            _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Containment, "Unsupported containment."),
        };
    }

    private List<string> Subtrees(ref LoweringState state, ImmutableArray<AqlContainment> operands, string? anchor, string? owner)
    {
        List<string> parts = [];
        foreach (AqlContainment operand in operands)
        {
            parts.Add(Subtree(ref state, operand, anchor, owner));
        }

        return parts;
    }

    private string ExistsVersion(ref LoweringState state, AqlClassExpression x, string? owner)
    {
        string alias = NewAlias(ref state, x.RmType == "VERSION" ? "v" : "o");
        List<string> parts = [VersionRow(ref state, x, alias, owner).Row];
        if (x.Contains is { } contained)
        {
            parts.Add(Subtree(ref state, contained, anchor: null, owner: alias));
        }

        return $"EXISTS (SELECT 1 FROM {VersionTable(x)} AS {alias} WHERE {string.Join(" AND ", parts)})";
    }

    private string ExistsClass(ref LoweringState state, AqlClassExpression x, string? anchor, string? owner)
    {
        string alias = NewAlias(ref state, "x");
        string from = $"dbo.Node AS {alias}";
        List<string> parts = [Match(ref state, alias, x)];
        if (anchor is not null)
        {
            parts.Add(SameVersionAs(state, alias, anchor));
            parts.Add(ContainedIn(alias, anchor));
        }
        else if (owner is not null)
        {
            parts.Add(SameVersionAs(state, alias, owner));
        }
        else
        {
            string version = NewAlias(ref state, "v");
            from += $" INNER JOIN dbo.ObjectVersion AS {version} ON {LatestLive(state, version, alias)}";
            parts.Add($"{InScope(state, alias)} AND {alias}.EhrId = {_ehr}.EhrId");
        }

        if (x.Contains is { } contained)
        {
            parts.Add(Subtree(ref state, contained, alias, owner: null));
        }

        return $"EXISTS (SELECT 1 FROM {from} WHERE {string.Join(" AND ", parts)})";
    }

    /// <summary>
    /// The class test of a stored node: its RM type (any of the family of an abstract one), archetype id and standard
    /// predicate. Of the standard predicates
    /// only a COMPOSITION's version uid is lowered; any other is refused rather than dropped, which would widen the
    /// match (M1-F11).
    /// </summary>
    private string Match(ref LoweringState state, string alias, AqlClassExpression x)
    {
        string text;
        if (RmTypeRegistry.Get(x.RmType).IsAbstract)
        {
            List<string> family = [];
            foreach (string type in StoredFamily(x.RmType))
            {
                family.Add(Text(ref state, type));
            }

            text = $"{alias}.RmType IN ({string.Join(", ", family)})";
        }
        else
        {
            text = $"{alias}.RmType = {Text(ref state, x.RmType)}";
        }

        if (x.ArchetypeId is { } archetypeId)
        {
            string id = Text(ref state, NodeId(archetypeId, "archetype id"));
            text += $" AND {alias}.ArchetypeNodeId = {id} AND DATALENGTH({alias}.ArchetypeNodeId) = DATALENGTH({id})";
        }

        if (x.StandardPredicate is { } predicate)
        {
            if (x.RmType != "COMPOSITION" || !predicate.Comparisons.All(c => IsPath(c.Path, "uid", "value")))
            {
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Predicate,
                    $"The standard predicate on {x.RmType} is not lowered to SQL; only COMPOSITION[uid/value ...] is.");
            }

            // A composition's uid is the id of the version it was stored as, which only the version row holds.
            string version = NewAlias(ref state, "u");
            ValueRef uid = Stored($"{version}.VersionUid");
            List<string> tests = [];
            foreach (AqlPredicateComparison c in predicate.Comparisons)
            {
                tests.Add(Compare(ref state, uid, c.Operator, Operand(c.Value)));
            }

            text += $" AND EXISTS (SELECT 1 FROM dbo.ObjectVersion AS {version} WHERE {SameVersionAs(state, version, alias)} AND {string.Join(" AND ", tests)})";
        }

        return text;
    }

    private static string SameVersionAs(LoweringState state, string alias, string other) =>
        $"{InScope(state, alias)} AND {alias}.EhrId = {other}.EhrId AND {alias}.ObjectUid = {other}.ObjectUid AND {alias}.TrunkVersion = {other}.TrunkVersion";

    private static string ContainedIn(string alias, string ancestor) =>
        $"{alias}.AncestorPath LIKE {ancestor}.AncestorPath + '%' AND {alias}.Ordinal <> {ancestor}.Ordinal";

    private static string LatestLive(LoweringState state, string version, string node) =>
        $"{InScope(state, version)} AND {version}.EhrId = {node}.EhrId AND {version}.ObjectUid = {node}.ObjectUid AND {version}.TrunkVersion = {node}.TrunkVersion AND {version}.IsLatest = 1 AND {version}.DataJson IS NOT NULL";

    /// <summary>
    /// The tenant of a joined Node, ObjectVersion or VersionedObject row and, when the root names one EHR by a GUID,
    /// that EHR's id as the bound parameter itself. The parameter restates what the row's chain of EhrId equalities
    /// already implies, so it never changes which rows match; it gives every source a (TenantId, EhrId) seek on its
    /// clustered or parent index, which SQL Server does not reliably derive through an outer join or a correlated
    /// EXISTS. Leaving it out when there is no such root keeps other statements, and their cached plans, unchanged.
    /// </summary>
    private static string InScope(LoweringState state, string alias) => state.EhrIdParameter is null
        ? $"{alias}.TenantId = @tenantId"
        : $"{alias}.TenantId = @tenantId AND {alias}.EhrId = {state.EhrIdParameter}";

    private string NodeId(AqlOperand operand, string what)
    {
        string value = operand switch
        {
            AqlNodeId id => id.Value,
            AqlParameter parameter => AqlScalar.FromParameter(parameter.Name, _arguments) is AqlScalar.TextValue text
                ? text.Value
                : throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The {what} parameter ${parameter.Name} must be a string."),
            _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Predicate, $"The {what} must be an id or a parameter."),
        };

        return SqlArchetypeNodeId.IsValid(value)
            ? value
            : throw new AqlNotSupportedException(AqlUnsupportedReason.Value, $"The {what} is not a valid archetype node id.");
    }

    // ----- EHR ------------------------------------------------------------------------------------------------

    private string EhrIdPredicate(ref LoweringState state, AqlEhrIdPredicate predicate)
    {
        EnsureEhrIdPath(predicate.Path.Segments.Select(s => (s.Attribute, s.Predicate)).ToList());
        string? parameter = EhrIdParameter(ref state, Operand(predicate.Value));
        state = state with { EhrIdParameter = parameter };
        return parameter is null ? "1 = 0" : $"{_ehr}.EhrId = {parameter}";
    }

    private static void EnsureEhrIdPath(IReadOnlyList<(string Attribute, AqlPredicate? Predicate)> segments)
    {
        if (segments is not [("ehr_id", null), ("value", null)])
        {
            string first = segments.Count > 0 ? segments[0].Attribute : "(none)";
            throw new AqlNotSupportedException(AqlUnsupportedReason.Path, $"The EHR attribute '{first}' is not supported; only ehr_id/value is.");
        }
    }

    private string EhrIdComparison(ref LoweringState state, AqlScalar scalar, AqlComparisonOperator op)
    {
        if (op is not (AqlComparisonOperator.Equal or AqlComparisonOperator.NotEqual))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, EhrIdSupport);
        }

        bool equal = op == AqlComparisonOperator.Equal;
        return EhrIdParameter(ref state, scalar) is { } name
            ? $"{_ehr}.EhrId {(equal ? "=" : "<>")} {name}"
            : equal ? "1 = 0" : "1 = 1";
    }

    /// <summary>
    /// Binds an EHR id as a uniqueidentifier, or returns null for an id that is not a GUID and so names no EHR: = then
    /// matches nothing and != every EHR.
    /// </summary>
    private static string? EhrIdParameter(ref LoweringState state, AqlScalar scalar)
    {
        if (scalar is not AqlScalar.TextValue text)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, EhrIdSupport);
        }

        return Guid.TryParseExact(text.Value, "D", out Guid guid)
            ? AddParameter(ref state, SqlDbType.UniqueIdentifier, guid)
            : null;
    }

    /// <summary>True for exactly <c>e/ehr_id/value</c>, which compares as a GUID rather than as text.</summary>
    private static bool IsEhrId(LoweringState state, AqlIdentifiedPath path) =>
        Lookup(state, path.Variable).Kind == VariableKind.Ehr && IsPath(path.Path, "ehr_id", "value");

    private static bool IsPath(AqlPath? path, params string[] attributes)
    {
        if (path is null || path.Segments.Length != attributes.Length)
        {
            return false;
        }

        for (int i = 0; i < attributes.Length; i++)
        {
            if (path.Segments[i].Predicate is not null || !string.Equals(path.Segments[i].Attribute, attributes[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // ----- Version metadata -----------------------------------------------------------------------------------

    /// <summary>
    /// Maps a path on an EHR, EHR_STATUS, FOLDER, VERSION or VERSIONED_OBJECT variable to the stored column that holds
    /// it, or to a value inside the version's commit audit or document. Only what the store keeps is mapped; anything
    /// else is refused by name rather than synthesized.
    /// </summary>
    private MetadataValue Metadata(VariableKind kind, string alias, string variable, AqlPath? path)
    {
        string what = kind switch
        {
            VariableKind.Ehr => "EHR",
            VariableKind.EhrStatus => "EHR_STATUS",
            VariableKind.Folder => "FOLDER",
            VariableKind.Version => "VERSION",
            _ => "VERSIONED_OBJECT",
        };
        if (path is null)
        {
            return kind switch
            {
                VariableKind.EhrStatus or VariableKind.Folder => new MetadataColumn(WholeDocument(alias)),
                VariableKind.Ehr => throw new AqlNotSupportedException(
                    AqlUnsupportedReason.StructuredValue,
                    "EHR object projection is not supported; select ehr_id/value or another EHR path.", AqlFeature.EhrMetadataPath)
                {
                    IsFeaturePublic = true,
                },
                _ => throw new AqlNotSupportedException(
                    AqlUnsupportedReason.StructuredValue,
                    $"The {what} variable {variable} cannot be selected as a whole; select a metadata path such as {variable}/uid/value.",
                    kind == VariableKind.Version ? AqlFeature.Version : AqlFeature.VersionedObject)
                {
                    IsFeaturePublic = true,
                },
            };
        }

        if (path.Segments.Any(s => s.Predicate is not null))
        {
            // Names the attributes only: a predicate can hold a value from the query.
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Predicate,
                $"The {what} path {string.Join('/', path.Segments.Select(s => s.Attribute))} has a predicate, which is not supported on version metadata.");
        }

        MetadataColumn Column(ValueRef reference) => new(reference);

        switch (kind)
        {
            case VariableKind.Ehr when path.Segments[0].Attribute == "ehr_status":
                // The current status: the row the FROM clause joins to gate the EHR.
                return StatusValue(_status, [.. path.Segments.Skip(1).Select(s => s.Attribute)]);
            case VariableKind.EhrStatus:
                return StatusValue(alias, [.. path.Segments.Select(s => s.Attribute)]);
            case VariableKind.Folder:
                return FolderValue(alias, [.. path.Segments.Select(s => s.Attribute)]);
            case VariableKind.Ehr when IsPath(path, "ehr_id"):
                return Column(HierObjectId($"{alias}.EhrId", EhrIdValue().V));
            case VariableKind.Ehr when IsPath(path, "system_id"):
                return Column(HierObjectId($"{alias}.SystemId", $"STRING_ESCAPE({alias}.SystemId, 'json')"));
            case VariableKind.Ehr when IsPath(path, "ehr_id", "value"):
                return Column(EhrIdValue());
            case VariableKind.Ehr when IsPath(path, "system_id", "value"):
                return Column(Stored($"{alias}.SystemId"));
            case VariableKind.Ehr when IsPath(path, "time_created", "value"):
                return Column(StoredInstant($"{alias}.TimeCreated"));
            case VariableKind.Ehr when IsPath(path, "time_created"):
                // The whole DV_DATE_TIME, as canonical JSON.
                string created = $"{alias}.TimeCreated";
                return Column(new ValueRef(
                    $"CONCAT(N'{{\"_type\":\"DV_DATE_TIME\",\"value\":\"', {UtcText(created)}, N'\"}}')",
                    $"CASE WHEN {created} IS NOT NULL THEN 5 END",
                    NoOwnerType,
                    ValueShape.Scalar,
                    null)
                {
                    Structured = AqlRmPathType.Of(RmTypeRegistry.Get("DV_DATE_TIME")),
                });
            case VariableKind.Ehr:
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Path,
                    $"The EHR path {path} is not lowered to SQL; only ehr_id, ehr_id/value, system_id, system_id/value, time_created, "
                    + "time_created/value and the EHR_STATUS paths under ehr_status are.");
            case VariableKind.Version when IsPath(path, "uid", "value"):
                return Column(Stored($"{alias}.VersionUid"));
            case VariableKind.Version when IsPath(path, "preceding_version_uid", "value"):
                return Column(Stored($"{alias}.PrecedingVersionUid"));
            case VariableKind.Version when IsPath(path, "contribution", "id", "value"):
                return Column(Stored($"LOWER(CONVERT(nvarchar(36), {alias}.ContributionUid))"));
            case VariableKind.Version when IsPath(path, "lifecycle_state", "defining_code", "code_string"):
                return Column(Stored($"{alias}.LifecycleState"));
            case VariableKind.Version when path.Segments[0].Attribute == "commit_audit":
                return AuditValue(alias, path);
            case VariableKind.Version:
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Path,
                    $"The VERSION path {path} is not lowered to SQL; only uid/value, preceding_version_uid/value, contribution/id/value, "
                    + "lifecycle_state/defining_code/code_string and commit_audit paths are.");
            case VariableKind.VersionedObject when IsPath(path, "uid", "value"):
                return Column(Stored($"LOWER(CONVERT(nvarchar(36), {alias}.ObjectUid))"));
            case VariableKind.VersionedObject when IsPath(path, "owner_id", "id", "value"):
                return Column(Stored($"LOWER(CONVERT(nvarchar(36), {alias}.EhrId))"));
            case VariableKind.VersionedObject when IsPath(path, "time_created", "value"):
                return Column(StoredInstant($"{alias}.TimeCreated"));
            default:
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Path,
                    $"The {what} path {path} is not lowered to SQL; only uid/value, owner_id/id/value and time_created/value are.");
        }
    }

    /// <summary>
    /// Types a path under <c>commit_audit</c> against AUDIT_DETAILS, so an attribute the RM does not define is refused
    /// rather than read as a missing value.
    /// </summary>
    private MetadataJson AuditValue(string alias, AqlPath path)
    {
        if (path.Segments.Length == 1)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.StructuredValue,
                "The VERSION path commit_audit cannot be selected as a whole; select a value inside it such as commit_audit/time_committed/value.");
        }

        AqlRmPathType current = AqlRmPathType.Of(RmTypeRegistry.Get("AUDIT_DETAILS"));
        List<string> tail = [];
        ValueShape shape = ValueShape.Scalar;
        AqlRmPathType? structured = null;
        var owners = AqlTextOwners.Text;
        for (int i = 1; i < path.Segments.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            string attribute = path.Segments[i].Attribute;
            owners = current.TextOwners(attribute);
            (AqlRmPathType next, bool multiple, _) = current.Advance(attribute, predicated: false);
            if (multiple && i < path.Segments.Length - 1)
            {
                throw new AqlNotSupportedException(AqlUnsupportedReason.RepeatedPath, $"'{attribute}' in the VERSION path {path} holds several values, which version metadata paths do not lower.");
            }

            tail.Add(attribute);
            shape = multiple || next.HasLocatable ? ValueShape.Bare : ValueShape.Scalar;
            structured = StructuredType(next, multiple);
            current = next;
        }

        return new MetadataJson(alias, $"{alias}.AuditJson", tail, shape, structured)
        {
            MayBeNumber = current.MayBeNumber,
            TextOwners = owners,
        };
    }

    /// <summary>
    /// A value of the EHR_STATUS version row <paramref name="row"/>: the whole document, its version uid column, one of
    /// the fixed document scalars, or an RM object inside the document. Scalars stay an exact allowlist: a scalar of
    /// other_details is archetyped content the store does not shred, so it is refused rather than approximated.
    /// </summary>
    private MetadataValue StatusValue(string row, string[] attributes)
    {
        if (attributes.Length == 0)
        {
            return new MetadataColumn(WholeDocument(row));
        }

        if (attributes is ["uid", "value"])
        {
            return new MetadataColumn(Stored($"{row}.VersionUid"));
        }

        if (StatusScalars.Any(scalar => scalar.AsSpan().SequenceEqual(attributes)))
        {
            // None of the allowlisted scalars is the text of a date, time or duration.
            return new MetadataJson(row, $"{row}.DataJson", attributes, ValueShape.Scalar) { TextOwners = AqlTextOwners.Text };
        }

        return DocumentType("EHR_STATUS", attributes)?.Shape == ValueShape.Object
            ? new MetadataJson(row, $"{row}.DataJson", attributes, ValueShape.Object)
            : throw new AqlNotSupportedException(
                AqlUnsupportedReason.Path,
                $"The EHR_STATUS path {string.Join('/', attributes)} is not lowered to SQL; only RM objects reached through single-valued steps, uid/value, "
                + string.Join(", ", StatusScalars.Select(scalar => string.Join('/', scalar))) + " are.");
    }

    /// <summary>A value of the FOLDER version row <paramref name="row"/>: its version uid column, or a value inside its document.</summary>
    private MetadataValue FolderValue(string row, string[] attributes)
    {
        if (attributes is ["uid", "value"])
        {
            return new MetadataColumn(Stored($"{row}.VersionUid"));
        }

        return DocumentType("FOLDER", attributes) is { } type
            ? new MetadataJson(row, $"{row}.DataJson", attributes, type.Shape, type.Structured)
            {
                MayBeNumber = type.MayBeNumber,
                TextOwners = type.Owners,
            }
            : throw new AqlNotSupportedException(
                AqlUnsupportedReason.Path,
                $"The FOLDER path {string.Join('/', attributes)} is not lowered to SQL; only RM attributes reached through single-valued steps are.");
    }

    /// <summary>
    /// The shape, any structured type, whether it may be a number and the owners of its text, of the value at <paramref name="attributes"/> inside a document of
    /// <paramref name="rmType"/>, or null when the RM defines no such attribute or a step before the last holds several values.
    /// </summary>
    private (ValueShape Shape, AqlRmPathType? Structured, bool MayBeNumber, AqlTextOwners Owners)? DocumentType(string rmType, string[] attributes)
    {
        AqlRmPathType current = AqlRmPathType.Of(RmTypeRegistry.Get(rmType));
        var owners = AqlTextOwners.Text;
        for (int i = 0; i < attributes.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (!current.Has(attributes[i]))
            {
                return null;
            }

            owners = current.TextOwners(attributes[i]);
            (current, bool multiple, _) = current.Advance(attributes[i], predicated: false);
            if (multiple)
            {
                return i == attributes.Length - 1 ? (ValueShape.Bare, null, current.MayBeNumber, owners) : null;
            }
        }

        ValueShape shape = current.IsObject ? ValueShape.Object
            : current.IsPrimitive ? ValueShape.Scalar
            : ValueShape.Mixed;
        return (shape, StructuredType(current, multiple: false), current.MayBeNumber, owners);
    }

    /// <summary>
    /// The canonical document of the version row <paramref name="row"/>, exactly as stored. Presence is the row's own
    /// key, so counting it never reads the document.
    /// </summary>
    private static ValueRef WholeDocument(string row) =>
        new($"{row}.DataJson", $"CASE WHEN {row}.TrunkVersion IS NOT NULL THEN 5 END", NoOwnerType, ValueShape.Object, null);

    /// <summary>The HIER_OBJECT_ID the store keeps only the value of; <paramref name="text"/> must already be safe in a JSON string.</summary>
    private static ValueRef HierObjectId(string column, string text) => new(
        $"CONCAT(N'{{\"_type\":\"HIER_OBJECT_ID\",\"value\":\"', {text}, N'\"}}')",
        $"CASE WHEN {column} IS NOT NULL THEN 5 END",
        NoOwnerType,
        ValueShape.Object,
        null);

    /// <summary>One comparison of a VERSION or VERSIONED_OBJECT standard predicate, as a test of the row <paramref name="alias"/>.</summary>
    private string MetadataTest(ref LoweringState state, VariableKind kind, string alias, AqlPredicateComparison comparison)
    {
        MetadataValue value = Metadata(kind, alias, alias, comparison.Path);
        if (value is MetadataJson { Structured: not null })
        {
            throw StructuredValue(comparison.Path.Segments[^1].Attribute, AqlFeature.VersionPredicate);
        }

        AqlScalar scalar = Operand(comparison.Value);
        if (value is MetadataColumn column)
        {
            return Compare(ref state, column.Reference, comparison.Operator, scalar);
        }

        var document = (MetadataJson)value;
        string json = NewAlias(ref state, "j");
        var reference = new ValueRef($"{json}.v", $"{json}.t", $"{json}.r", ValueShape.Scalar, null) { TextOwners = document.TextOwners };
        return $"EXISTS (SELECT 1 FROM ({JsonScalarSelect(ref state, document.Document, document.Tail)}) AS {json} "
            + $"WHERE {Compare(ref state, reference, comparison.Operator, scalar)})";
    }

    private static ValueRef Stored(string column) =>
        new(column, $"CASE WHEN {column} IS NOT NULL THEN 1 END", NoOwnerType, ValueShape.Scalar, null);

    /// <summary>A stored UTC <c>datetime2</c> as the DV_DATE_TIME text the store commits, to the millisecond.</summary>
    private static ValueRef StoredInstant(string column) =>
        new(UtcText(column), $"CASE WHEN {column} IS NOT NULL THEN 1 END", DateTimeType, ValueShape.Scalar, null);

    private static string UtcText(string column) =>
        $"(CONVERT(nvarchar(19), {column}, 126) + N'.' + RIGHT(N'00' + CONVERT(nvarchar(3), DATEPART(millisecond, {column})), 3) + N'+00:00')";

    // ----- Paths ----------------------------------------------------------------------------------------------

    private static Variable Lookup(LoweringState state, string name)
    {
        if (!state.Variables.TryGetValue(name, out Variable? variable))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Path, $"The variable {name} is not declared in FROM.");
        }

        if (variable.InsideOr)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Path,
                $"The variable {name} is declared inside an OR containment branch and cannot be referenced: an OR only qualifies its parent.");
        }

        return variable;
    }

    private ValueRef Resolve(ref LoweringState state, AqlIdentifiedPath path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        RejectVariablePredicate(path);
        Variable variable = Lookup(state, path.Variable);
        if (variable.Kind != VariableKind.Node)
        {
            MetadataValue value = Metadata(variable.Kind, variable.Alias, path.Variable, path.Path);
            if (value is MetadataColumn column)
            {
                return column.Reference;
            }

            var document = (MetadataJson)value;
            return JsonScalar(ref state, document.Row, document.Document, document.Tail) with
            {
                Shape = document.Shape,
                Structured = document.Structured,
                MayBeNumber = document.MayBeNumber,
                TextOwners = document.TextOwners,
            };
        }

        ImmutableArray<AqlPathSegment> segments = path.Path is null ? [] : path.Path.Segments;
        int lastPredicated = -1;
        for (int i = 0; i < segments.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (segments[i].Predicate is not null)
            {
                lastPredicated = i;
            }
        }

        string node = variable.Alias;
        string repeatedParent = node;
        string pendingRelative = string.Empty;
        List<string> tail = [];
        AqlRmPathType current = variable.Type!;
        ValueShape shape = ValueShape.Scalar;
        AqlRmPathType? structured = null;
        bool mayBeStructured = false;
        var owners = AqlTextOwners.Text;
        for (int i = 0; i < segments.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            AqlPathSegment segment = segments[i];
            owners = current.TextOwners(segment.Attribute);
            (AqlRmPathType next, bool multiple, bool mayMultiply) = current.Advance(segment.Attribute, segment.Predicate is not null);
            if (segment.Predicate is { } predicate)
            {
                node = Chain(ref state, node, pendingRelative + "/" + segment.Attribute + "[" + PredicateNodeId(segment, predicate) + "]", multiple);
                pendingRelative = string.Empty;
                if (state.Leaf is null && mayMultiply)
                {
                    // Skip singular joins when checking the grain: two multiplying children of the same
                    // repeating ancestor (or FROM binding) would form a Cartesian product.
                    if (state.ProjectedRepeatedChildren.TryGetValue(repeatedParent, out string? child) && child != node)
                    {
                        throw new AqlNotSupportedException(AqlUnsupportedReason.RepeatedPath, $"Independent projected path fan-out from variable {path.Variable} is not supported.");
                    }

                    state = state with { ProjectedRepeatedChildren = state.ProjectedRepeatedChildren.SetItem(repeatedParent, node) };
                    repeatedParent = node;
                }
            }
            else
            {
                if (i < segments.Length - 1 && multiple)
                {
                    throw new AqlNotSupportedException(
                        AqlUnsupportedReason.RepeatedPath,
                        $"'{segment.Attribute}' holds several values; select one with an archetype node id predicate such as {segment.Attribute}[at0001], which names each occurrence.");
                }

                if (i < lastPredicated)
                {
                    if (next.IsOpen || next.HasLocatable)
                    {
                        throw new AqlNotSupportedException(
                            AqlUnsupportedReason.RepeatedPath,
                            $"'{segment.Attribute}' is a locatable step followed by a predicated step; it needs its own archetype node id predicate.");
                    }

                    pendingRelative += "/" + segment.Attribute;
                }
                else
                {
                    // An object that is not a LOCATABLE, such as a DV_TEXT, is a data value and is selected like a scalar.
                    tail.Add(segment.Attribute);
                    shape = multiple ? ValueShape.Bare : next.HasLocatable ? ValueShape.Object : ValueShape.Scalar;
                    structured = StructuredType(next, multiple);
                    mayBeStructured = next.IsAmbiguous;
                }
            }

            current = next;
        }

        if (tail.Count == 0)
        {
            return WholeNode(node, node == variable.Alias ? variable.Version : null);
        }

        return JsonScalar(ref state, node, $"{node}.JsonFragment", tail) with
        {
            Shape = shape,
            Structured = structured,
            MayBeStructured = mayBeStructured,
            MayBeNumber = current.MayBeNumber,
            TextOwners = owners,
        };
    }

    /// <summary>
    /// A whole stored node. Where <paramref name="version"/> names its version row, the root is read from that row: a
    /// composition is its version's document, so it comes from the stored document, as EHR_STATUS and FOLDER do, not
    /// from the node index's copy of it.
    /// </summary>
    private static ValueRef WholeNode(string node, string? version) => new(
        version is null
            ? $"{node}.JsonFragment"
            : $"CASE WHEN {node}.ParentOrdinal IS NULL THEN {version}.DataJson ELSE {node}.JsonFragment END",
        $"CASE WHEN {node}.Ordinal IS NULL THEN NULL ELSE 5 END",
        NoOwnerType,
        ValueShape.Object,
        $"CONCAT({node}.EhrId, N'/', {node}.ObjectUid, N'/', {node}.TrunkVersion, N'/', {node}.Ordinal)");

    /// <summary>Resolves a selected path: a scalar or, unless rows are made distinct by it, a value that is or may be a whole object.</summary>
    private ValueRef Selected(ref LoweringState state, AqlIdentifiedPath path)
    {
        ValueRef reference = Resolve(ref state, path);
        return reference.Shape switch
        {
            ValueShape.Scalar => reference,
            ValueShape.Object or ValueShape.Mixed when !_query.Select.Distinct => reference,
            ValueShape.Object or ValueShape.Mixed => throw BareObject(path, reference.Shape, AqlFeature.SelectDistinct),
            _ => throw BareObject(path, reference.Shape, AqlFeature.PathColumn),
        };
    }

    /// <summary>
    /// Resolves a path that <paramref name="feature"/> orders by or computes with, which needs a scalar: the JSON of an
    /// object or of a repeated attribute is not a value.
    /// </summary>
    private ValueRef Projected(ref LoweringState state, AqlIdentifiedPath path, AqlFeature feature) =>
        RequireScalar(Resolve(ref state, path), path, feature);

    private static ValueRef RequireScalar(ValueRef reference, AqlIdentifiedPath path, AqlFeature feature) =>
        reference.Shape != ValueShape.Scalar ? throw BareObject(path, reference.Shape, feature)
        : reference.Structured is not null ? throw StructuredValue(path.Path!.Segments[^1].Attribute, feature)
        : reference;

    /// <summary>
    /// Resolves a path that <paramref name="feature"/> compares in WHERE. A value that is or may be a whole object, or is
    /// structured, is refused; a repeated attribute is an array, whose type equals no operand's, so its comparison is false as for any
    /// other type.
    /// </summary>
    private ValueRef Compared(ref LoweringState state, AqlIdentifiedPath path, AqlFeature feature)
    {
        ValueRef reference = Resolve(ref state, path);
        return reference.Shape == ValueShape.Bare ? reference : RequireScalar(reference, path, feature);
    }

    /// <summary>
    /// The refusal of an operation over a path that is not a scalar. It names the last attribute, which typing the path
    /// has matched to the RM, and never the path itself: its predicates hold text the caller wrote. The caller may be told
    /// the feature when the value is or may be a whole object, but not for a repeated attribute, whose refusal is older.
    /// </summary>
    private static AqlNotSupportedException BareObject(AqlIdentifiedPath path, ValueShape shape, AqlFeature feature) =>
        new(shape == ValueShape.Bare ? AqlUnsupportedReason.RepeatedPath : AqlUnsupportedReason.StructuredValue,
            $"{(path.Path is null ? "A whole variable" : $"'{path.Path.Segments[^1].Attribute}'")} is a bare object "
            + "(a whole RM object, a value that may be one, or a repeated attribute), "
            + $"which {feature} does not support; use a scalar or data value path inside it.", feature)
        {
            IsFeaturePublic = shape is ValueShape.Object or ValueShape.Mixed,
        };

    private string PredicateNodeId(AqlPathSegment segment, AqlPredicate predicate)
    {
        if (predicate.ArchetypeNodeId is null || predicate.NameValue is not null || predicate.Comparisons.Length > 0)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Predicate,
                $"The predicate on '{segment.Attribute}' is not supported; only a plain archetype node id predicate such as [at0001] is.");
        }

        return NodeId(predicate.ArchetypeNodeId, "node id predicate");
    }

    private string Chain(ref LoweringState state, string parent, string relative, bool repeated)
    {
        string key = parent + "\0" + relative;
        if (state.Chains.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        if (state.Leaf is { } leaf)
        {
            if (!leaf.Chains.TryGetValue(key, out existing))
            {
                existing = NewAlias(ref state, "k");
                string sql = ChainJoin(ref state, existing, parent, relative);
                state = state with
                {
                    Leaf = leaf with
                    {
                        Joins = leaf.Joins.Add((existing, sql)),
                        Chains = leaf.Chains.Add(key, existing),
                        Aliases = leaf.Aliases.Add(existing),
                    },
                    Logical = state.Logical.Add(existing, LogicalOf(state, parent) + "\0" + relative),
                    Repeated = repeated ? state.Repeated.Add(existing) : state.Repeated,
                };
            }

            Touch(ref state, existing);
            return existing;
        }

        string alias = NewAlias(ref state, "k");
        string join = ChainJoin(ref state, alias, parent, relative);
        state = state with
        {
            Joins = state.Joins.Add(join),
            OrderNodes = state.OrderNodes.Add(NodeKey(alias)),
            Chains = state.Chains.Add(key, alias),
        };
        return alias;
    }

    private static string ChainJoin(ref LoweringState state, string alias, string parent, string relative) =>
        $"LEFT JOIN dbo.Node AS {alias} ON {SameVersionAs(state, alias, parent)} AND {alias}.ParentOrdinal = {parent}.Ordinal "
        + $"AND {alias}.ArchetypePath = CASE WHEN {parent}.ParentOrdinal IS NULL THEN N'' ELSE {parent}.ArchetypePath END + {Text(ref state, relative)}";

    /// <summary>
    /// Resolves every projected path before the WHERE clause, so the chains it joins are the shared ones that WHERE
    /// leaves then reuse. Assemble resolves the same paths again and finds them cached.
    /// </summary>
    private void JoinProjectedChains(ref LoweringState state)
    {
        foreach (AqlColumn column in _query.Select.Columns)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            switch (column.Expression)
            {
                case AqlAggregate { Function: AqlAggregateFunction.Count, Argument: not null } count:
                    CountArgument(ref state, count);
                    break;
                case AqlAggregate { Argument: { } argument }:
                    Resolve(ref state, argument);
                    break;
                case AqlIdentifiedPath path:
                    Selected(ref state, path);
                    break;
                case AqlFunctionCall call:
                    JoinCallPaths(ref state, call);
                    break;
            }
        }

        if (!_query.Select.Distinct)
        {
            foreach (AqlOrderBy order in _query.OrderBy)
            {
                Ordered(ref state, order.Path);
            }
        }
    }

    private string Witnessed(ref LoweringState state, LeafScope scope, IReadOnlySet<string> aliases, string text)
    {
        List<string> joins = [];
        foreach ((string alias, string sql) in scope.Joins)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (aliases.Contains(alias))
            {
                joins.Add(" " + sql);
            }
        }

        return joins.Count == 0
            ? text
            : $"EXISTS (SELECT 1 FROM (SELECT 1 AS o) AS {NewAlias(ref state, "g")}{string.Concat(joins)} WHERE {text})";
    }

    /// <summary>
    /// The scalar at <paramref name="tail"/> inside <paramref name="json"/>, which belongs to the row
    /// <paramref name="row"/>: a node's fragment or a version's commit audit.
    /// </summary>
    private ValueRef JsonScalar(ref LoweringState state, string row, string json, IReadOnlyList<string> tail)
    {
        string key = json + "\0" + string.Join('.', tail);
        if (state.Scalars.TryGetValue(key, out ValueRef? existing))
        {
            return existing;
        }

        if (state.Leaf is { } scope && scope.Scalars.TryGetValue(key, out (ValueRef Reference, string Alias) hit))
        {
            Touch(ref state, hit.Alias);
            return hit.Reference;
        }

        string alias = NewAlias(ref state, "a");
        string join = $"OUTER APPLY ({JsonScalarSelect(ref state, json, tail)}) AS {alias}";
        var reference = new ValueRef($"{alias}.v", $"{alias}.t", $"{alias}.r", ValueShape.Scalar, null);

        // A scalar reads one row's JSON and yields at most one row, so it only belongs to a leaf when its row does.
        if (state.Leaf is { } leaf && leaf.Aliases.Contains(row))
        {
            state = state with
            {
                Leaf = leaf with
                {
                    Joins = leaf.Joins.Add((alias, join)),
                    Scalars = leaf.Scalars.Add(key, (reference, alias)),
                },
            };
            Touch(ref state, alias);
        }
        else
        {
            state = state with { Joins = state.Joins.Add(join), Scalars = state.Scalars.Add(key, reference) };
        }

        return reference;
    }

    /// <summary>The value (v), JSON type (t) and owner RM type (r) at <paramref name="tail"/>; every key is a bound parameter.</summary>
    private string JsonScalarSelect(ref LoweringState state, string json, IReadOnlyList<string> tail)
    {
        string parent = "$" + string.Concat(tail.Take(tail.Count - 1).Select(attribute => "." + attribute));

        // The RM type of the value's owner tells a date-time from a free string; only a "value" attribute has one.
        string owner = tail[^1] == "value" ? $"JSON_VALUE({json}, {Text(ref state, parent + "._type")})" : NoOwnerType;
        return $"SELECT j.[value] AS v, j.[type] AS t, {owner} AS r FROM OPENJSON({json}, {Text(ref state, parent)}) AS j "
            + $"WHERE j.[key] COLLATE {Bin2} = {Text(ref state, tail[^1])}";
    }

    // ----- Conditions -----------------------------------------------------------------------------------------

    private AqlScalar Operand(AqlOperand operand) => operand switch
    {
        AqlLiteral literal => AqlScalar.FromLiteral(literal),
        AqlParameter parameter => AqlScalar.FromParameter(parameter.Name, _arguments),
        AqlIdentifiedPath => throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, "Comparing a path with another path is not supported; compare a path with a literal or a parameter."),
        _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, $"The operand {operand} is not supported."),
    };

    private string Condition(ref LoweringState state, AqlCondition condition)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        Lowered<string> lowered = condition.Accept(_conditions, state);
        state = lowered.State;
        return lowered.Result;
    }

    private string Matches(ref LoweringState state, AqlMatches matches)
    {
        List<string> tests = [];
        foreach (AqlOperand value in matches.Values)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            tests.Add(Comparison(ref state, matches.Left, AqlComparisonOperator.Equal, value, AqlFeature.MatchesValues));
        }

        return "(" + string.Join(" OR ", tests) + ")";
    }

    private static string Flag(string predicate) => $"(CASE WHEN {predicate} THEN 1 ELSE 0 END = 1)";

    private string Exists(ref LoweringState state, AqlIdentifiedPath path)
    {
        ValueRef reference = Resolve(ref state, path);
        return Flag($"{reference.T} IS NOT NULL AND {reference.T} <> 0");
    }

    private string Comparison(ref LoweringState state, AqlIdentifiedPath left, AqlComparisonOperator op, AqlOperand right, AqlFeature feature)
    {
        // The path first: a structured value is refused by name whatever it is compared with.
        ValueRef reference = Compared(ref state, left, feature);
        return Comparison(ref state, left, reference, op, Operand(right));
    }

    private string Comparison(ref LoweringState state, AqlIdentifiedPath left, ValueRef reference, AqlComparisonOperator op, AqlScalar scalar) =>
        IsEhrId(state, left) ? EhrIdComparison(ref state, scalar, op) : Compare(ref state, reference, op, scalar);

    private string Compare(ref LoweringState state, ValueRef reference, AqlComparisonOperator op, AqlScalar scalar)
    {
        string test = scalar switch
        {
            AqlScalar.NumberValue number =>
                $"{reference.T} = 2 AND {ExactNumber(reference)} {Symbol(op)} {Decimal(ref state, number.Value)}",
            AqlScalar.BooleanValue boolean when op is AqlComparisonOperator.Equal or AqlComparisonOperator.NotEqual =>
                $"{reference.T} = 3 AND {reference.V} {Symbol(op)} {Text(ref state, boolean.Value ? "true" : "false")}",
            AqlScalar.BooleanValue => throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, "A boolean can only be compared with = or !=."),
            AqlScalar.TextValue text => StringOperandComparison(ref state, reference, op, text.Value),
            AqlScalar.InstantValue instant => InstantComparison(ref state, reference, op, instant.Value),
            _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, "Unsupported comparison operand."),
        };
        return Flag(test);
    }

    /// <summary>
    /// A string operand against a value of the type its row holds: a DV_DATE_TIME, DV_DATE, DV_TIME or DV_DURATION by the
    /// value the string names, any other text by its characters. A string that names no value of the stored type does not
    /// match, whatever the operator, and is refused where only that one type can be.
    /// </summary>
    private static string StringOperandComparison(ref LoweringState state, ValueRef reference, AqlComparisonOperator op, string text)
    {
        AqlTextOwners owners = reference.TextOwners;
        AqlInstant operand = AqlInstant.Read(text);
        if (owners == AqlTextOwners.DateTime)
        {
            return operand.Value is { } only
                ? InstantComparison(ref state, reference, op, only)
                : throw new AqlNotSupportedException(AqlUnsupportedReason.Value, operand.Refusal!);
        }

        if (owners is AqlTextOwners.Date or AqlTextOwners.Time or AqlTextOwners.Duration)
        {
            return TemporalComparison(ref state, reference, owners, op, text)
                ?? throw new AqlNotSupportedException(AqlUnsupportedReason.Value, OtherTypeRefusal(owners));
        }

        List<string> tests = [];
        bool mayBeDateTime = owners.HasFlag(AqlTextOwners.DateTime);
        if (owners == AqlTextOwners.None || owners.HasFlag(AqlTextOwners.Text))
        {
            string textual = mayBeDateTime ? IsTextual(reference) : $"{reference.T} = {JsonString}";
            if ((owners & AqlTextOwners.Partial) != 0)
            {
                textual += $" AND ISNULL({reference.R}, N'') NOT IN {PartialTypes}";
            }

            tests.Add($"{textual} AND {TextComparison(reference, op, Text(ref state, text))}");
        }

        if (mayBeDateTime && operand.Value is { } instant)
        {
            tests.Add(InstantComparison(ref state, reference, op, instant));
        }

        foreach (AqlTextOwners owner in TemporalOwners)
        {
            if (owners.HasFlag(owner) && TemporalComparison(ref state, reference, owner, op, text) is { } test)
            {
                tests.Add(test);
            }
        }

        return tests switch
        {
            [] => "1 = 0",
            [string single] => single,
            _ => $"({tests[0]}) OR {string.Join(" OR ", tests.Skip(1))}",
        };
    }

    private static string InstantComparison(ref LoweringState state, ValueRef reference, AqlComparisonOperator op, DateTimeOffset instant) =>
        $"(CASE WHEN {reference.T} = 1 AND {IsInstantType(reference)} THEN {ExactStoredInstant(reference.V)} END) "
        + $"{Symbol(op)} {Instant(ref state, instant)}";

    private static string TextComparison(ValueRef reference, AqlComparisonOperator op, string parameter)
    {
        string v = reference.V;
        string equal = $"{v} COLLATE {Bin2} = {parameter} COLLATE {Bin2} AND DATALENGTH({v}) = DATALENGTH({parameter})";
        return op switch
        {
            AqlComparisonOperator.Equal => equal,
            AqlComparisonOperator.NotEqual => $"NOT ({equal})",
            _ => $"{TextKey(v)} {Symbol(op)} {TextKey(parameter)}",
        };
    }

    private static string OffsetShape(string v) =>
        $"({v} COLLATE {Bin2} LIKE N'%Z' OR {v} COLLATE {Bin2} LIKE N'%+[0-9][0-9]:[0-9][0-9]' OR {v} COLLATE {Bin2} LIKE N'%-[0-9][0-9]:[0-9][0-9]')";

    private string Like(ref LoweringState state, AqlLike like)
    {
        if (IsEhrId(state, like.Left))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.LikePattern, "LIKE on the EHR id is not supported.");
        }

        ValueRef reference = Compared(ref state, like.Left, AqlFeature.Like);
        string pattern = like.Pattern switch
        {
            AqlStringLiteral literal => literal.Value,
            AqlParameter parameter when AqlScalar.FromParameter(parameter.Name, _arguments) is AqlScalar.TextValue text => text.Value,
            _ => throw new AqlNotSupportedException(AqlUnsupportedReason.LikePattern, "A LIKE pattern must be a string literal or a string parameter."),
        };
        CheckLikePatternLength(pattern.Length);

        var translated = new StringBuilder(pattern.Length);
        foreach (char c in pattern)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            switch (c)
            {
                case '*':
                    translated.Append('%');
                    break;
                case '?':
                    translated.Append('_');
                    break;
                case '%' or '_' or '[' or '\\':
                    translated.Append('\\').Append(c);
                    break;
                default:
                    translated.Append(c);
                    break;
            }
        }

        CheckLikePatternLength(translated.Length);
        return Flag($"{reference.T} = 1 AND {reference.V} COLLATE {Bin2} LIKE {Text(ref state, translated.ToString())} COLLATE {Bin2} ESCAPE N'\\'");
    }

    private static void CheckLikePatternLength(int codeUnits)
    {
        if (codeUnits > MaxLikePatternCodeUnits)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.LikePattern, $"A LIKE pattern must fit {MaxLikePatternCodeUnits} UTF-16 code units after translation.");
        }
    }

    // ----- Projection, ordering and assembly -------------------------------------------------------------------

    private CompiledAqlQuery Assemble(LoweringState state, long skip, long take, NumericCount? numericCount)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        AqlColumn[] columns = [.. _query.Select.Columns];
        bool aggregate = columns.Any(c => c.Expression is AqlAggregate);
        bool backward = TopIsBackward();
        if (aggregate && columns.Any(c => c.Expression is AqlIdentifiedPath or AqlFunctionCall))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Aggregate, "Mixing an aggregate with a path or function column is not supported (there is no GROUP BY); select only aggregates and literals, or only paths, functions and literals.");
        }

        if (aggregate && !_query.OrderBy.IsDefaultOrEmpty)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Aggregate, "ORDER BY cannot be combined with aggregate columns, which return one row.");
        }

        var resultColumns = new List<AqlResultColumn>();
        var projections = new List<AqlProjection>();
        var select = new List<string>();
        var selectedPaths = new List<(string Key, ValueRef Reference)>();

        // Each non-aggregate column in order: a selected path's index, or a literal's bound parameter.
        var outputs = new List<(int Path, string? Literal)>();
        var visitor = new ProjectionVisitor(this);
        for (int i = 0; i < columns.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            AqlColumn column = columns[i];
            string name = column.Alias ?? "#" + i.ToString(CultureInfo.InvariantCulture);
            Lowered<Selection> lowered = ((AqlNode)column.Expression).Accept(visitor, state);
            state = lowered.State;
            Selection selection = lowered.Result;
            resultColumns.Add(new AqlResultColumn(name, selection.Path));
            projections.Add(selection.Projection);
            if (selection.Reference is { } reference)
            {
                outputs.Add((selectedPaths.Count, null));
                if (_query.Select.Distinct && reference.MayBeNumber && column.Expression is AqlIdentifiedPath path)
                {
                    reference = GuardedValue(ref state, path, reference);
                }

                selectedPaths.Add((selection.Key ?? "#fn" + i.ToString(CultureInfo.InvariantCulture), reference));
            }
            else if (selection.Literal is { } parameter)
            {
                if (aggregate)
                {
                    select.Add($"{parameter} AS l{outputs.Count.ToString(CultureInfo.InvariantCulture)}");
                }

                outputs.Add((-1, parameter));
            }
            else
            {
                select.AddRange(selection.Fragments);
            }
        }

        // Built last: resolving ORDER BY paths below can still add joins.
        string QueryableEhrs() => $"dbo.Ehr AS {_ehr} INNER JOIN dbo.ObjectVersion AS {_status} ON {InScope(state, _status)} "
            + $"AND {_status}.EhrId = {_ehr}.EhrId AND {_status}.ObjectUid = {_ehr}.EhrStatusUid AND {_status}.IsLatest = 1 "
            + $"AND JSON_VALUE({_status}.DataJson, '$.is_queryable') = 'true'";

        string FromClause() => QueryableEhrs() + string.Concat(state.Joins.Select(j => " " + j));

        if (aggregate)
        {
            string whereAggregate = string.Join(" AND ", state.Where);
            CompiledAqlQuery json = Finish(state,
                $"SELECT {string.Join(", ", select)} FROM {FromClause()} WHERE {whereAggregate}", resultColumns, projections, isAggregate: true);
            return numericCount is null ? json : NumericStatement(state, numericCount, json);
        }

        bool distinct = _query.Select.Distinct;
        var orderKeys = new List<string>();
        var ordered = new HashSet<string>(StringComparer.Ordinal);
        var guardedTypes = new List<string>();

        // SQL rejects an expression listed twice, so a repeated ORDER BY path or tiebreaker keeps its first direction.
        void AddOrderKey(ValueRef reference, string? direction)
        {
            if (ordered.Add(reference.V + "|" + reference.T))
            {
                orderKeys.Add(direction is null ? TieBreakKey(reference) : OrderKey(reference, direction));
                if (direction is not null && reference.MayBeStructured)
                {
                    guardedTypes.Add(reference.T);
                }
            }
        }

        ValueRef Distinct(int index) => new($"d.v{index}", $"d.t{index}", $"d.r{index}", ValueShape.Scalar, null)
        {
            MayBeStructured = selectedPaths[index].Reference.MayBeStructured,
        };

        // A structured column is grouped by its stored JSON but sorted by a scalar read from each group, once per column.
        var groupScalars = new Dictionary<int, (ValueRef Reference, string Join)>();
        ValueRef DistinctKey(int index, AqlIdentifiedPath path)
        {
            if (selectedPaths[index].Reference.Structured is not { } structured)
            {
                return Distinct(index);
            }

            if (structured.OrderScalar is not { } scalar)
            {
                throw StructuredValue(path.Path!.Segments[^1].Attribute, AqlFeature.OrderBy);
            }

            if (!groupScalars.TryGetValue(index, out (ValueRef Reference, string Join) read))
            {
                string alias = NewAlias(ref state, "k");
                read = (
                    new ValueRef($"{alias}.v", $"{alias}.t", $"{alias}.r", ValueShape.Scalar, null),
                    $" OUTER APPLY ({JsonScalarSelect(ref state, $"CASE WHEN d.t{index} = 5 THEN d.v{index} END", [scalar])}) AS {alias}");
                groupScalars.Add(index, read);
            }

            return read.Reference;
        }

        foreach (AqlOrderBy order in _query.OrderBy)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            string direction = order.Direction == AqlSortDirection.Descending ? "DESC" : "ASC";
            if (distinct)
            {
                string key = PathKey(order.Path);
                int index = selectedPaths.FindIndex(s => s.Key == key);
                if (index < 0)
                {
                    Ordered(ref state, order.Path);
                    throw new AqlNotSupportedException(AqlUnsupportedReason.Ordering, $"With DISTINCT, ORDER BY {order.Path} must be one of the selected paths.");
                }

                // Not guarded: the rows are out of scope here. Whether a key refuses depends on what the groups aggregate, so
                // it runs after FROM and WHERE. Only for a whole value (DistinctKey) it depends on a column they group by, so
                // there the plan alone keeps hidden values out (F256).
                AddOrderKey(DistinctKey(index, order.Path), direction);
            }
            else
            {
                AddOrderKey(GuardedValue(ref state, order.Path, Ordered(ref state, order.Path)), direction);
            }
        }

        string where = string.Join(" AND ", state.Where);

        // The select list (each path as v{i}, t{i} and each literal as l{k}, in column order) and the names the
        // BACKWARD wrapper reads them back by, so the materializer sees the same columns in either direction.
        var list = new List<string>();
        var names = new List<string>();
        for (int k = 0; k < outputs.Count; k++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            (int index, string? literal) = outputs[k];
            if (literal is null)
            {
                string i = index.ToString(CultureInfo.InvariantCulture);
                ValueRef reference = distinct ? Distinct(index) : selectedPaths[index].Reference;
                list.Add($"{reference.V} AS v{i}, {reference.T} AS t{i}");
                names.Add($"b.v{i}, b.t{i}");
            }
            else
            {
                string l = "l" + k.ToString(CultureInfo.InvariantCulture);
                list.Add($"{literal} AS {l}");
                names.Add("b." + l);
            }
        }

        string source;
        if (distinct && selectedPaths.Count == 0)
        {
            // DISTINCT over literals alone is one row when anything matches: a single witness stands in for the groups.
            source = $"(SELECT TOP (1) {_ehr}.EhrId AS g FROM {FromClause()} WHERE {where}) AS d";
            orderKeys.Add("d.g");
        }
        else if (distinct)
        {
            // Grouped rather than DISTINCT so the RM type, which only orders the group, never splits equal values.
            // Literals are constant per row, so they stay outside the grouping and the order.
            var inner = new List<string>();
            var groups = new List<string>();
            for (int i = 0; i < selectedPaths.Count; i++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                ValueRef reference = selectedPaths[i].Reference;
                if (reference.MayBeNumber)
                {
                    // Every spelling of one number is one group, which shows the first of them; other values are as below.
                    inner.Add($"MIN({reference.V} COLLATE {Bin2}) AS v{i}, {reference.T} AS t{i}, MIN({reference.R}) AS r{i}");
                    groups.Add($"CASE WHEN {reference.T} = {JsonNumber} THEN {NumberKey(reference.V)} ELSE {reference.V} END COLLATE {Bin2}, {reference.T}, "
                        + $"CASE WHEN {reference.T} = {JsonNumber} THEN 0 ELSE DATALENGTH({reference.V}) END");
                }
                else
                {
                    inner.Add($"{reference.V} COLLATE {Bin2} AS v{i}, {reference.T} AS t{i}, MIN({reference.R}) AS r{i}");
                    groups.Add($"{reference.V} COLLATE {Bin2}, {reference.T}, DATALENGTH({reference.V})");
                }

                AddOrderKey(Distinct(i), null);
            }

            source = $"(SELECT {string.Join(", ", inner)} FROM {FromClause()} WHERE {where} GROUP BY {string.Join(", ", groups)}) AS d"
                + string.Concat(groupScalars.Values.Select(read => read.Join));
        }
        else
        {
            source = $"{FromClause()} WHERE {where}";
            orderKeys.Add($"{_ehr}.EhrId");
            foreach (string key in state.OrderNodes)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                orderKeys.Add(key);
            }
        }

        string keys = string.Join(", ", orderKeys);
        string selectList = string.Join(", ", list);
        if (!backward)
        {
            string hint = !distinct && SerialRowSelection(state) ? SerialHint : string.Empty;
            string page = Paging(ref state, skip, take);
            string guard = guardedTypes.Count == 0 ? string.Empty : StructuredOrderGuard(HoldsStructured(guardedTypes)) + ", ";
            return Finish(state, $"SELECT {selectList} FROM {source} ORDER BY {guard}{keys} {page}{hint}", resultColumns, projections, isAggregate: false);
        }

        // TOP n BACKWARD is the last n rows of the complete stable order, returned in that order: number the rows
        // once, keep the tail, and page within it. The executor's skip and take already slice the n-row window.
        string count = AddParameter(ref state, SqlDbType.BigInt, (long)_query.Select.Top!.Count);
        string paging = Paging(ref state, skip, take);

        // ROW_NUMBER cannot order by a window aggregate, so the guard is a column of every numbered row, read outside.
        (string held, string outerGuard) = guardedTypes.Count == 0
            ? (string.Empty, string.Empty)
            : ($", {HoldsStructured(guardedTypes)} AS u", StructuredOrderGuard("b.u") + ", ");
        return Finish(state,
            $"SELECT {string.Join(", ", names)} FROM (SELECT {selectList}, ROW_NUMBER() OVER (ORDER BY {keys}) AS rn, COUNT_BIG(*) OVER () AS rc{held} "
            + $"FROM {source}) AS b WHERE b.rn > b.rc - {count} ORDER BY {outerGuard}b.rn {paging}",
            resultColumns,
            projections,
            isAggregate: false);
    }

    /// <summary>
    /// Plain TOP and TOP FORWARD are the first rows, which the executor's window already selects; BACKWARD needs
    /// the compiler. An unknown direction is refused rather than read as forward.
    /// </summary>
    private bool TopIsBackward()
    {
        AqlTopDirection? direction = _query.Select.Top?.Direction;
        switch (direction)
        {
            case null or AqlTopDirection.Forward:
                return false;
            case AqlTopDirection.Backward when _query.OrderBy.IsDefaultOrEmpty:
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Ordering,
                    "TOP BACKWARD needs ORDER BY: without an order there are no last rows to take.");
            case AqlTopDirection.Backward:
                return true;
            default:
                throw new AqlNotSupportedException(AqlUnsupportedReason.Ordering, $"The TOP direction {direction} is not supported.");
        }
    }

    /// <summary>The statement-local hint an eligible scoped row selection ends in; see <see cref="SerialRowSelection"/>.</summary>
    private const string SerialHint = " OPTION (MAXDOP 1)";

    /// <summary>
    /// True when an ordinary forward row selection is confined to one EHR the root named by a valid GUID and joins at
    /// least one stored row chain (a node or VERSION row, so not an EHR, EHR_STATUS or FOLDER value), over current versions
    /// only. For one EHR those joins are a short run of index seeks that the optimizer otherwise spreads over parallel
    /// operators on poor row estimates; a serial plan avoids that exchange cost. Aggregates, DISTINCT and BACKWARD are
    /// excluded by the caller, and a population or a version history is left to the optimizer, which may do better
    /// in parallel. The hint is a constant, so it changes neither the rows nor the plan-cache key by EHR.
    /// </summary>
    private bool SerialRowSelection(LoweringState state) =>
        state.EhrIdParameter is not null && state.OrderNodes.Count > 0 && !SelectsAcrossVersions(_query.From.Contains);

    /// <summary>
    /// True when a VERSION in the subtree is not just the latest one: <c>ALL_VERSIONS</c>, or no selector but a
    /// predicate on the version's own metadata, which ranges over every stored version (see <see cref="VersionRow"/>).
    /// </summary>
    private bool SelectsAcrossVersions(AqlContainment? containment)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return containment switch
        {
            AqlClassExpression x => (x.RmType == "VERSION"
                    && (x.VersionSelector == AqlVersionSelector.AllVersions
                        || (x.VersionSelector is null && x.StandardPredicate is not null)))
                || SelectsAcrossVersions(x.Contains),
            AqlContainmentAnd and => and.Operands.Any(SelectsAcrossVersions),
            AqlContainmentOr or => or.Operands.Any(SelectsAcrossVersions),
            _ => false,
        };
    }

    private static string Paging(ref LoweringState state, long skip, long take) =>
        $"OFFSET {AddParameter(ref state, SqlDbType.BigInt, skip)} ROWS FETCH NEXT {AddParameter(ref state, SqlDbType.BigInt, take)} ROWS ONLY";

    private static CompiledAqlQuery Finish(
        LoweringState state, string sql, List<AqlResultColumn> columns, List<AqlProjection> projections, bool isAggregate) =>
        new(sql, [.. state.Parameters.Select(p => p.Materialize())], columns, projections, isAggregate);

    private static string PathKey(AqlIdentifiedPath path)
    {
        RejectVariablePredicate(path);
        return path.Variable.ToUpperInvariant() + "/" + path.Path;
    }

    private static void RejectVariablePredicate(AqlIdentifiedPath path)
    {
        if (path.Predicate is not null)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Predicate,
                $"A predicate on the variable {path.Variable} is not supported; put supported root constraints in the FROM class expression.");
        }
    }

    /// <summary>
    /// Lowers one aggregate column into <paramref name="select"/> through an explicit mapping per function, so no
    /// function is ever emitted as another (M1-F8).
    /// </summary>
    private AqlProjection Aggregate(ref LoweringState state, AqlAggregate function, List<string> select) => function.Function switch
    {
        AqlAggregateFunction.Count => Count(ref state, function, select),
        AqlAggregateFunction.Min => Extreme(ref state, function.Argument!, "MIN", AqlFeature.Min, select),
        AqlAggregateFunction.Max => Extreme(ref state, function.Argument!, "MAX", AqlFeature.Max, select),
        AqlAggregateFunction.Sum => Total(ref state, function.Argument!, AqlProjectionKind.Sum, "SUM", AqlFeature.Sum, select),
        AqlAggregateFunction.Avg => Total(ref state, function.Argument!, AqlProjectionKind.Average, "AVG", AqlFeature.Avg, select),
        _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Aggregate, $"The aggregate function {function.Function} is not supported."),
    };

    private AqlProjection Count(ref LoweringState state, AqlAggregate function, List<string> select)
    {
        if (function.Argument is null)
        {
            select.Add("COUNT_BIG(*)");
            return new AqlProjection(AqlProjectionKind.Count, "COUNT");
        }

        ValueRef reference = CountArgument(ref state, function);
        if (function.Distinct && reference.NodeKey is null && reference.MayBeNumber)
        {
            reference = GuardedValue(ref state, function.Argument, reference);
        }

        string present = $"{reference.T} IS NOT NULL AND {reference.T} <> 0";
        string distinctKey = reference.NodeKey ?? $"CONCAT({reference.T}, N':', DATALENGTH({reference.V}), N':', {reference.V} COLLATE {Bin2})";
        if (reference.NodeKey is null && reference.MayBeNumber)
        {
            distinctKey = $"CASE WHEN {reference.T} = {JsonNumber} THEN {NumberKey(reference.V)} COLLATE {Bin2} ELSE {distinctKey} END";
        }

        select.Add(function.Distinct
            ? $"COUNT_BIG(DISTINCT CASE WHEN {present} THEN {distinctKey} END)"
            : $"COUNT_BIG(CASE WHEN {present} THEN 1 END)");
        return new AqlProjection(AqlProjectionKind.Count, "COUNT");
    }

    private ValueRef AggregatedScalar(ref LoweringState state, AqlIdentifiedPath argument, string name, AqlFeature feature)
    {
        ValueRef target = Resolve(ref state, argument);
        if (target.Shape != ValueShape.Scalar)
        {
            AqlNotSupportedException refusal = BareObject(argument, target.Shape, feature);
            throw new AqlNotSupportedException(refusal.ReasonCode, $"{name} of a bare object is not supported. " + refusal.Message, feature)
            {
                IsFeaturePublic = refusal.IsFeaturePublic,
            };
        }

        if (target.Structured is not null)
        {
            throw StructuredValue(argument.Path!.Segments[^1].Attribute, feature);
        }

        if (IsEhrId(state, argument))
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Aggregate, $"{name} of the EHR is not supported; select a scalar path such as {argument.Variable}/ehr_id/value.");
        }

        return target;
    }

    private AqlProjection Extreme(ref LoweringState state, AqlIdentifiedPath argument, string name, AqlFeature feature, List<string> select)
    {
        ValueRef target = GuardedValue(ref state, argument, AggregatedScalar(ref state, argument, name, feature));

        // Seven columns: the number, text and instant extremes, then how many numbers, strings, instants and others
        // were seen, which tells the materializer what the extremes mean and whether the path mixes kinds.
        string isPartial = $"{target.T} = {JsonString} AND {IsPartial(target)}";
        string text = $"CASE WHEN {isPartial} THEN {AqlUnsupportedValue.Raise(AqlUnsupportedValue.Partial, target.V)} ELSE {TextKey(target.V)} END";
        string instant = $"{target.T} = {JsonString} AND {IsInstantType(target)}";
        select.Add($"{name}({ExactNumber(target)})");
        select.Add($"{name}(CASE WHEN {IsTextual(target)} THEN {text} END COLLATE {Bin2})");
        select.Add($"{name}(CASE WHEN {instant} THEN {InstantKey(target)} END COLLATE {Bin2})");
        select.Add($"COUNT_BIG(CASE WHEN {target.T} = {JsonNumber} THEN 1 END)");
        select.Add($"COUNT_BIG(CASE WHEN {IsTextual(target)} THEN 1 END)");
        select.Add($"COUNT_BIG(CASE WHEN {instant} THEN 1 END)");
        select.Add($"COUNT_BIG(CASE WHEN {target.T} IS NOT NULL AND {target.T} NOT IN (0, 1, 2) THEN 1 END)");
        return new AqlProjection(AqlProjectionKind.MinMax, name);
    }

    /// <summary>
    /// SUM and AVG share four columns: the sums of the exact numbers' truncated integer parts (<c>decimal(38,0)</c>)
    /// and of their fractions (<c>decimal(38,18)</c>), then the counts of numbers and of other values. Each number is
    /// below 1e20 with at most 18 places, so neither SQL sum can overflow below 1e18 rows, and no partial sum's order
    /// can make SQL refuse a total the materializer can return. The materializer adds the two sums exactly and, for
    /// AVG, divides by the count only when the quotient needs no rounding; SQL <c>AVG</c> is never emitted.
    /// </summary>
    private AqlProjection Total(ref LoweringState state, AqlIdentifiedPath argument, AqlProjectionKind kind, string name, AqlFeature feature, List<string> select)
    {
        ValueRef target = GuardedValue(ref state, argument, AggregatedScalar(ref state, argument, name, feature));
        string number = ExactNumber(target);
        select.Add($"SUM(CONVERT(decimal(38, 0), ROUND({number}, 0, 1)))");
        select.Add($"SUM(CONVERT({NumberText}, {number} % 1))");
        select.Add($"COUNT_BIG(CASE WHEN {target.T} = {JsonNumber} THEN 1 END)");
        select.Add($"COUNT_BIG(CASE WHEN {target.T} IS NOT NULL AND {target.T} NOT IN (0, 2) THEN 1 END)");
        return new AqlProjection(kind, name);
    }

    /// <summary>
    /// The value COUNT tests for presence. A distinct count needs an identity: a scalar's value or a node's key, which an
    /// object read from a document does not have.
    /// </summary>
    private ValueRef CountArgument(ref LoweringState state, AqlAggregate count)
    {
        AqlIdentifiedPath argument = count.Argument!;
        Variable variable = Lookup(state, argument.Variable);
        if (variable.Kind == VariableKind.Ehr && argument.Path is null && argument.Predicate is null)
        {
            return EhrIdValue();
        }

        ValueRef reference = Resolve(ref state, argument);
        return reference.Shape == ValueShape.Scalar
            || (reference.Shape is ValueShape.Object or ValueShape.Mixed && (!count.Distinct || reference.NodeKey is not null))
            ? reference
            : throw BareObject(argument, reference.Shape, count.Distinct ? AqlFeature.CountDistinct : AqlFeature.CountPath);
    }

    // Keep the JSON type tag column-dependent: SQL disallows constant sort expressions and constant GROUP BY keys.
    private ValueRef EhrIdValue() => new(
        $"LOWER(CONVERT(nvarchar(36), {_ehr}.EhrId))",
        $"CASE WHEN {_ehr}.EhrId IS NOT NULL THEN 1 END",
        NoOwnerType,
        ValueShape.Scalar,
        null);

    // ----- Parameters and aliases ------------------------------------------------------------------------------

    private static string NewAlias(ref LoweringState state, string prefix)
    {
        state = state with { AliasCounter = state.AliasCounter + 1 };
        return prefix + state.AliasCounter.ToString(CultureInfo.InvariantCulture);
    }

    private static string AddParameter(ref LoweringState state, SqlDbType type, object value)
    {
        if (state.Parameters.Count >= MaxParameters)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Complexity, $"The query needs more than {MaxParameters} bound values.");
        }

        string name = "@p" + state.Parameters.Count.ToString(CultureInfo.InvariantCulture);
        state = state with { Parameters = state.Parameters.Add(new ParameterSpec(name, type, value)) };
        return name;
    }

    private static string Text(ref LoweringState state, string value) => AddParameter(ref state, SqlDbType.NVarChar, value);

    private static string Bit(ref LoweringState state, bool value) => AddParameter(ref state, SqlDbType.Bit, value);

    // Bound as a SqlDecimal already at scale 18: SqlClient rescales a System.Decimal in System.Decimal arithmetic,
    // which overflows for magnitudes of 1e10 and over, while every value in the domain fits decimal(38,18).
    private static string Decimal(ref LoweringState state, decimal value) =>
        AddParameter(ref state, SqlDbType.Decimal, SqlDecimal.ConvertToPrecScale(new SqlDecimal(value), 38, 18));

    private static string Instant(ref LoweringState state, DateTimeOffset value) =>
        AddParameter(ref state, SqlDbType.DateTimeOffset, value);

    private sealed record ParameterSpec(string Name, SqlDbType Type, object Value)
    {
        public SqlParameter Materialize() => Type switch
        {
            SqlDbType.NVarChar => new(Name, Type, -1) { Value = Value },
            SqlDbType.Decimal => new(Name, Type) { Precision = 38, Scale = ((SqlDecimal)Value).Scale, SqlValue = Value },
            SqlDbType.DateTimeOffset => new(Name, Type) { Scale = 7, Value = Value },
            _ => new(Name, Type) { Value = Value },
        };
    }

    // Ask the caller's dictionary for each spelling, preserving its comparer. Leave missing values and type
    // checks to lowering so the first refusal still comes from the same pass. Shape admission bounds this walk.
    // The source document must remain valid through capture of its element, not through subsequent lowering.
    private sealed class ArgumentSnapshot(IReadOnlyDictionary<string, object?> source, CancellationToken cancellationToken)
        : DefaultAqlExpressionVisitor<ImmutableDictionary<string, object?>.Builder, object?>
    {
        public override object? VisitParameter(AqlParameter node, ImmutableDictionary<string, object?>.Builder context)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!context.ContainsKey(node.Name) && source.TryGetValue(node.Name, out object? value))
            {
                context.Add(node.Name, value is JsonElement { ValueKind: not JsonValueKind.Undefined } json ? json.Clone() : value);
            }

            return null;
        }
    }

    /// <summary>The joins of one scope of WHERE leaves, each keyed by the alias it defines, in the order they must run.</summary>
    private sealed record LeafScope
    {
        public ImmutableList<(string Alias, string Sql)> Joins { get; init; } = [];

        public ImmutableDictionary<string, string> Chains { get; init; } = ImmutableDictionary.Create<string, string>(StringComparer.Ordinal);

        public ImmutableDictionary<string, (ValueRef Reference, string Alias)> Scalars { get; init; } =
            ImmutableDictionary.Create<string, (ValueRef, string)>(StringComparer.Ordinal);

        public ImmutableHashSet<string> Aliases { get; init; } = ImmutableHashSet.Create<string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// What one condition touched in the scope it compiled in: the aliases it needs joined, and the repeated chains, by
    /// scope-independent identity, whose occurrence it tests.
    /// </summary>
    private sealed record OperandTrace
    {
        public ImmutableHashSet<string> Aliases { get; init; } = ImmutableHashSet.Create<string>(StringComparer.Ordinal);

        public ImmutableHashSet<string> Keys { get; init; } = ImmutableHashSet.Create<string>(StringComparer.Ordinal);

        /// <summary>The variables whose rows an operand of an AND reads.</summary>
        public ImmutableHashSet<string> Variables { get; init; } = ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase);

        public OperandTrace Claim(IEnumerable<string> keys) => this with { Keys = Keys.Union(keys) };
    }

    private enum ValueShape
    {
        /// <summary>A JSON value that can be compared, ordered and aggregated, unless <see cref="ValueRef.Structured"/> says otherwise.</summary>
        Scalar,

        /// <summary>A whole RM object; it can be selected, counted and tested, but its JSON is not a value to compare or order by.</summary>
        Object,

        /// <summary>
        /// A value inside a document that may be a primitive or a whole RM object, as its owners declare it differently.
        /// It is selected like a scalar and otherwise has only the uses of an <see cref="Object"/>.
        /// </summary>
        Mixed,

        /// <summary>A whole repeated attribute, or a locatable inside a commit audit, which only WHERE can test.</summary>
        Bare,
    }

    private enum VariableKind
    {
        Ehr,

        /// <summary>A stored LOCATABLE node in <c>dbo.Node</c>.</summary>
        Node,

        /// <summary>A row of <c>dbo.ObjectVersion</c>, a tombstone included.</summary>
        Version,

        /// <summary>A row of <c>dbo.VersionedObject</c>.</summary>
        VersionedObject,

        /// <summary>
        /// An EHR_STATUS version row of <c>dbo.ObjectVersion</c>: the EHR's current status, or under a VERSION that
        /// version's own row.
        /// </summary>
        EhrStatus,

        /// <summary>
        /// A FOLDER version row of <c>dbo.ObjectVersion</c>: the EHR's latest live directory, or under a VERSION that
        /// version's own row.
        /// </summary>
        Folder,
    }

    /// <summary>
    /// A declared variable. <paramref name="Type"/> is set for a node, and <paramref name="Version"/>, the version row its
    /// whole document is read from, for a COMPOSITION.
    /// </summary>
    private sealed record Variable(string Alias, VariableKind Kind, bool InsideOr, AqlRmPathType? Type, string? Version = null)
    {
        /// <summary>True for a VERSION that contains something, which a tombstone cannot.</summary>
        public bool HasContents { get; init; }
    }

    private sealed record ValueRef(string V, string T, string R, ValueShape Shape, string? NodeKey)
    {
        /// <summary>
        /// The RM type of a value that, when present, is certainly one RM object other than a LOCATABLE. Its text is its
        /// stored JSON, which identifies it but is not an operand. Null for a scalar, a LOCATABLE, a repeated attribute and
        /// a value that may be a primitive.
        /// </summary>
        public AqlRmPathType? Structured { get; init; }

        /// <summary>
        /// True when the value may be a primitive or an object or array, which only its stored type tells. ORDER BY one is
        /// guarded; see <see cref="HoldsStructured"/>.
        /// </summary>
        public bool MayBeStructured { get; init; }

        /// <summary>True when the stored value may be a JSON number, whose text is one of several spellings of its value.</summary>
        public bool MayBeNumber { get; init; }

        /// <summary>
        /// The kinds of value the text can belong to: what <see cref="R"/> says when it is fixed, else every kind unless the
        /// path's RM types rule some out.
        /// </summary>
        public AqlTextOwners TextOwners { get; init; } =
            R == NoOwnerType ? AqlTextOwners.Text : R == DateTimeType ? AqlTextOwners.DateTime : AqlTextOwners.Any;
    }

    /// <summary>A metadata path's value: a stored column, or a value inside a version row's JSON document.</summary>
    private abstract record MetadataValue;

    private sealed record MetadataColumn(ValueRef Reference) : MetadataValue;

    /// <summary>
    /// The value at <paramref name="Tail"/> inside <paramref name="Document"/>, a JSON column of the row
    /// <paramref name="Row"/>; <paramref name="Structured"/> is as for <see cref="ValueRef.Structured"/>.
    /// </summary>
    private sealed record MetadataJson(
        string Row, string Document, IReadOnlyList<string> Tail, ValueShape Shape, AqlRmPathType? Structured = null) : MetadataValue
    {
        /// <summary>As for <see cref="ValueRef.MayBeNumber"/>; false for the EHR_STATUS scalars, which are text and booleans.</summary>
        public bool MayBeNumber { get; init; }

        /// <summary>As for <see cref="ValueRef.TextOwners"/>.</summary>
        public AqlTextOwners TextOwners { get; init; } = AqlTextOwners.Any;
    }

    private sealed record Witness(string Alias, AqlClassExpression Expression, ImmutableArray<string> Extras);
}
