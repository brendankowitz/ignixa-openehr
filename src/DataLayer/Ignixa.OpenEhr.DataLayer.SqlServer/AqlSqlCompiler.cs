// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Data;
using System.Data.SqlTypes;
using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Aql.Ast;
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
/// version, tombstones included, while the data under it comes from that same version only. An EHR_STATUS is not
/// shredded into nodes: under EHR it is the current status row that gates queryability, under VERSION that version's
/// own row, and only a fixed set of its scalars is read. Comparisons are two-valued and typed by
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
/// Paths are typed against the RM before they run (<see cref="AqlRmPathType"/>), a bare object (a whole node or a
/// repeated attribute) is never selected, ordered on or aggregated, and a path or an AND that has no single meaning is
/// refused with a named reason rather than answered with NULL or a guess.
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
    private const string StatusWhole =
        "EHR_STATUS cannot be selected as a whole; select a scalar such as subject/external_ref/id/value.";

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
    private readonly IReadOnlyDictionary<string, object?> _arguments;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<string, Variable> _variables = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SqlParameter> _parameters = [];
    private readonly List<string> _joins = [];
    private readonly List<string> _where = [];
    private readonly List<string> _orderNodes = [];
    private readonly Dictionary<string, string> _chains = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _projectedRepeatedChildren = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ValueRef> _scalars = new(StringComparer.Ordinal);
    private readonly HashSet<string> _repeated = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _logical = new(StringComparer.Ordinal);
    private readonly DateTimeOffset _now;

    /// <summary>The EHR row every query ranges over.</summary>
    private readonly string _ehr;

    /// <summary>
    /// The EHR's current EHR_STATUS version, joined by every query because it gates whether the EHR is queryable at
    /// all; a root or EHR-contained EHR_STATUS variable reads this row.
    /// </summary>
    private readonly string _status;
    private LeafScope? _leaf;
    private OperandTrace? _trace;
    private int _aliasCounter;

    /// <summary>
    /// The parameter a root <c>EHR[ehr_id/value = ...]</c> bound its id to, or null when the query does not name one
    /// EHR by a GUID. See <see cref="InScope"/>.
    /// </summary>
    private string? _ehrIdParameter;

    private AqlSqlCompiler(AqlQuery query, IReadOnlyDictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        _query = query;
        _arguments = arguments;
        _cancellationToken = cancellationToken;

        // Read once, to the millisecond AQL date-times carry, so every temporal call in the query agrees.
        DateTimeOffset now = DateTimeOffset.Now;
        _now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        _ehr = NewAlias("e");
        _status = NewAlias("s");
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
        bool jsonOnly, SqlServerAqlOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AqlFeature[] unsupported = [.. query.Features.Where(feature => !Supports(feature)).Order()];
        cancellationToken.ThrowIfCancellationRequested();
        if (unsupported.Length > 0)
        {
            throw new AqlNotSupportedException($"Unsupported SQL Server AQL features: {string.Join(", ", unsupported)}.", unsupported[0]);
        }

        new AqlSqlShapeBudget(options ?? new SqlServerAqlOptions()).Check(query, cancellationToken);
        CompiledAqlQuery compiled = new AqlSqlCompiler(query, arguments, cancellationToken).Build(tenantId, skip, take, jsonOnly);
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
        _ => "<=",
    };

    private CompiledAqlQuery Build(int tenantId, long skip, long take, bool jsonOnly)
    {
        _parameters.Add(SqlParameters.Int("@tenantId", tenantId));
        AqlClassExpression from = _query.From;
        bool ehrRoot = from.RmType == "EHR";
        AqlContainment? top = ehrRoot ? from.Contains : from;
        if (ehrRoot && from.Variable is { } ehrVariable)
        {
            AddVariable(ehrVariable, new Variable(_ehr, VariableKind.Ehr, InsideOr: false, Type: null));
        }

        // A root other than EHR stands where the EHR's contents would: it is contained by an implicit EHR.
        Declare(top, inOr: false, parent: VariableKind.Ehr);
        _where.Add($"{_ehr}.TenantId = @tenantId");
        if (ehrRoot && from.EhrId is { } ehrPredicate)
        {
            _where.Add(EhrIdPredicate(ehrPredicate));
        }

        BindChildren(top, anchor: null, chain: [], owner: null);
        JoinProjectedChains();
        if (_query.Where is { } where)
        {
            _where.Add(Condition(where));
        }

        return Assemble(skip, take, jsonOnly ? null : NumericPopulation());
    }

    // ----- Containment ---------------------------------------------------------------------------------------

    private void Declare(AqlContainment? containment, bool inOr, VariableKind parent)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        switch (containment)
        {
            case AqlClassExpression x:
                (VariableKind kind, RmTypeInfo? type) = ValidateClass(x, parent);
                if (x.Variable is { } name)
                {
                    string alias = kind switch
                    {
                        VariableKind.Version => NewAlias("v"),
                        VariableKind.VersionedObject => NewAlias("o"),

                        // Under EHR it is the current status the FROM clause already joins; under VERSION, that version's row.
                        VariableKind.EhrStatus when parent == VariableKind.Ehr => _status,
                        VariableKind.EhrStatus => NewAlias("h"),
                        _ => NewAlias("n"),
                    };
                    AddVariable(name, new Variable(alias, kind, inOr, type));
                }

                Declare(x.Contains, inOr, kind);
                break;
            case AqlContainmentAnd and:
                foreach (AqlContainment operand in and.Operands)
                {
                    Declare(operand, inOr, parent);
                }

                break;
            case AqlContainmentOr or:
                foreach (AqlContainment operand in or.Operands)
                {
                    Declare(operand, inOr: true, parent);
                }

                break;
        }
    }

    /// <summary>
    /// Variable names are case-insensitive; a second declaration would silently rebind the first to another alias, so
    /// it is rejected here, before any path resolves, whatever produced the AST.
    /// </summary>
    private void AddVariable(string name, Variable variable)
    {
        if (!_variables.TryAdd(name, variable))
        {
            throw new AqlNotSupportedException(
                $"The variable '{name}' is declared more than once (names are case-insensitive); each containment variable needs a distinct name.");
        }
    }

    /// <summary>
    /// Classifies one class expression by what contains it and refuses a shape the lowering cannot bind: VERSIONED_OBJECT
    /// directly under EHR, VERSION directly under EHR or VERSIONED_OBJECT, and stored nodes elsewhere.
    /// </summary>
    private static (VariableKind Kind, RmTypeInfo? Type) ValidateClass(AqlClassExpression x, VariableKind parent)
    {
        if (x.EhrId is not null)
        {
            throw new AqlNotSupportedException($"An ehr_id predicate is only supported on EHR, not on {x.RmType}.");
        }

        switch (x.RmType)
        {
            case "VERSIONED_OBJECT":
                if (parent != VariableKind.Ehr)
                {
                    throw new AqlNotSupportedException("A VERSIONED_OBJECT may only be contained directly by EHR, not by another class expression.");
                }

                return x.ArchetypeId is null
                    ? (VariableKind.VersionedObject, null)
                    : throw new AqlNotSupportedException("A VERSIONED_OBJECT has no archetype, so an archetype id predicate on it is not supported.");
            case "VERSION":
                if (parent is not (VariableKind.Ehr or VariableKind.VersionedObject))
                {
                    throw new AqlNotSupportedException("A VERSION may only be contained directly by EHR or VERSIONED_OBJECT, not by another class expression.");
                }

                return x.ArchetypeId is null
                    ? (VariableKind.Version, null)
                    : throw new AqlNotSupportedException("A VERSION has no archetype, so an archetype id predicate on it is not supported.");
            case "EHR_STATUS":
                return ValidateStatus(x, parent);
        }

        if (parent == VariableKind.VersionedObject)
        {
            throw new AqlNotSupportedException($"A VERSIONED_OBJECT may only contain VERSION, not {x.RmType}.");
        }

        if (!RmTypeRegistry.TryGet(x.RmType, out RmTypeInfo? type))
        {
            throw new AqlNotSupportedException($"The RM type {x.RmType} is not known.");
        }

        if (type.IsAbstract)
        {
            throw new AqlNotSupportedException($"The abstract RM type {x.RmType} cannot be queried; name a concrete type.");
        }

        if (!type.Conforms("LOCATABLE") || x.RmType == "FOLDER")
        {
            throw new AqlNotSupportedException($"{x.RmType} is not stored as queryable nodes, so it cannot be contained.");
        }

        if (x.RmType == "COMPOSITION" && parent is not (VariableKind.Ehr or VariableKind.Version))
        {
            throw new AqlNotSupportedException("A COMPOSITION may only be contained directly by EHR or VERSION, not by another class expression.");
        }

        return (VariableKind.Node, type);
    }

    /// <summary>
    /// An EHR_STATUS is a version row, not shredded nodes, so only its own scalars are lowered: it may stand under EHR
    /// (the current status) or VERSION (that version's status) and can neither carry a predicate nor contain anything.
    /// </summary>
    private static (VariableKind Kind, RmTypeInfo? Type) ValidateStatus(AqlClassExpression x, VariableKind parent)
    {
        if (parent is not (VariableKind.Ehr or VariableKind.Version))
        {
            throw new AqlNotSupportedException("An EHR_STATUS may only be contained directly by EHR or VERSION, not by another class expression.");
        }

        if (x.ArchetypeId is not null)
        {
            throw new AqlNotSupportedException("An archetype id predicate on EHR_STATUS is not lowered to SQL.");
        }

        if (x.StandardPredicate is not null)
        {
            throw new AqlNotSupportedException("A predicate on EHR_STATUS is not lowered to SQL; filter its scalars in WHERE instead.");
        }

        return x.Contains is null
            ? (VariableKind.EhrStatus, null)
            : throw new AqlNotSupportedException("An EHR_STATUS contains nothing stored as queryable nodes, so CONTAINS under it is not supported.");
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
    private void BindChildren(AqlContainment? containment, string? anchor, IReadOnlyList<Witness> chain, string? owner)
    {
        foreach (AqlContainment child in Flatten(containment))
        {
            if (!HasNamed(child))
            {
                _where.Add(Subtree(child, anchor, owner));
                continue;
            }

            var x = (AqlClassExpression)child;
            if (x.RmType == "EHR_STATUS")
            {
                BindStatus(x, owner);
                continue;
            }

            if (x.RmType is "VERSION" or "VERSIONED_OBJECT")
            {
                // Each contained row belongs to exactly one version and one object, so joining an anonymous one
                // instead of testing it adds no rows.
                BindVersion(x, owner);
                continue;
            }

            if (x.Variable is not null)
            {
                BindNamed(x, anchor, chain, owner);
                continue;
            }

            // An anonymous class expression above a named one is a witness that must contain it.
            var witness = new Witness(NewAlias("w"), x);
            List<AqlContainment> children = [.. Flatten(x.Contains)];
            AqlContainment[] bearing = [.. children.Where(c => HasNamed(c))];
            if (bearing.Length > 1)
            {
                throw new AqlNotSupportedException(
                    $"An anonymous {x.RmType} that contains several named variables is not supported: each variable would need its own {x.RmType} witness. Name the {x.RmType}.");
            }

            foreach (AqlContainment other in children.Where(c => !HasNamed(c)))
            {
                witness.Extras.Add(Subtree(other, witness.Alias, owner: null));
            }

            BindChildren(bearing[0], anchor, [.. chain, witness], owner);
        }
    }

    private void BindNamed(AqlClassExpression x, string? anchor, IReadOnlyList<Witness> chain, string? owner)
    {
        string alias = _variables[x.Variable!].Alias;
        _orderNodes.Add(NodeKey(alias));
        List<string> on = [Match(alias, x)];
        if (anchor is not null)
        {
            on.Add(SameVersionAs(alias, anchor));
        }
        else if (owner is not null)
        {
            // The containing VERSION already chose the version; reapplying latest-live here would drop history.
            on.Add(SameVersionAs(alias, owner));
        }
        else
        {
            on.Add($"{InScope(alias)} AND {alias}.EhrId = {_ehr}.EhrId");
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
            on.Add(WitnessChain(chain, 0, anchor, alias));
        }

        _joins.Add($"INNER JOIN dbo.Node AS {alias} ON {string.Join(" AND ", on)}");
        if (anchor is null && owner is null)
        {
            string version = NewAlias("v");
            _joins.Add($"INNER JOIN dbo.ObjectVersion AS {version} ON {LatestLive(version, alias)}");
        }

        BindChildren(x.Contains, alias, [], owner: null);
    }

    /// <summary>
    /// Joins a VERSION or VERSIONED_OBJECT row, named or a witness over named contents, and binds its contents to it.
    /// </summary>
    private void BindVersion(AqlClassExpression x, string? owner)
    {
        bool isVersion = x.RmType == "VERSION";
        string alias = x.Variable is { } name ? _variables[name].Alias : NewAlias(isVersion ? "v" : "o");
        _orderNodes.Add(isVersion ? $"{alias}.EhrId, {alias}.ObjectUid, {alias}.TrunkVersion" : $"{alias}.EhrId, {alias}.ObjectUid");
        _joins.Add($"INNER JOIN {VersionTable(x)} AS {alias} ON {VersionRow(x, alias, owner)}");
        BindChildren(x.Contains, anchor: null, chain: [], owner: alias);
    }

    /// <summary>
    /// Joins a named EHR_STATUS. Under EHR it is the current status row the FROM clause already joins; under a VERSION
    /// it is that version's own row, so a historical status keeps its own identity and content while the EHR stays
    /// gated by its current status. A version row is unique, so the join adds no rows and no order key.
    /// </summary>
    private void BindStatus(AqlClassExpression x, string? owner)
    {
        if (owner is null)
        {
            return;
        }

        // Named, as it contains nothing that could make an anonymous one bear a name; only a VERSION may own it.
        string alias = _variables[x.Variable!].Alias;
        _joins.Add($"INNER JOIN dbo.ObjectVersion AS {alias} ON {SameVersionAs(alias, owner)} AND {StatusOf(alias)}");
    }

    /// <summary>The version row <paramref name="version"/> is a version of the EHR's status, not a tombstone.</summary>
    private string StatusOf(string version) => $"{version}.ObjectUid = {_ehr}.EhrStatusUid AND {version}.DataJson IS NOT NULL";

    private static string NodeKey(string alias) => $"{alias}.EhrId, {alias}.ObjectUid, {alias}.TrunkVersion, {alias}.Ordinal";

    private static string VersionTable(AqlClassExpression x) => x.RmType == "VERSION" ? "dbo.ObjectVersion" : "dbo.VersionedObject";

    /// <summary>
    /// The rows of one VERSION or VERSIONED_OBJECT: the tenant's, under the EHR or the containing object, and for a
    /// VERSION those its selector and own-metadata predicate choose. A tombstone is a version too; it only has no
    /// data for a contained class to match.
    /// </summary>
    private string VersionRow(AqlClassExpression x, string alias, string? owner)
    {
        List<string> parts = [InScope(alias)];
        VariableKind kind;
        if (x.RmType == "VERSION")
        {
            kind = VariableKind.Version;
            parts.Add(owner is null
                ? $"{alias}.EhrId = {_ehr}.EhrId"
                : $"{alias}.EhrId = {owner}.EhrId AND {alias}.ObjectUid = {owner}.ObjectUid");

            // Without a selector the latest version is meant, unless the version's own metadata picks among them.
            switch (x.VersionSelector)
            {
                case AqlVersionSelector.LatestVersion:
                case null when x.StandardPredicate is null:
                    parts.Add($"{alias}.IsLatest = 1");
                    break;
                case AqlVersionSelector.AllVersions:
                case null:
                    break;
                default:
                    // A selector added to the AST later must not silently select every version (M1-F11).
                    throw new AqlNotSupportedException($"The version selector {x.VersionSelector} on VERSION is not lowered to SQL.");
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
            foreach (AqlPredicateComparison comparison in predicate.Comparisons)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                parts.Add(MetadataTest(kind, alias, comparison));
            }
        }

        return string.Join(" AND ", parts);
    }

    private string WitnessChain(IReadOnlyList<Witness> chain, int index, string? anchor, string final)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        Witness witness = chain[index];
        string? container = index == 0 ? anchor : chain[index - 1].Alias;
        List<string> parts = [SameVersionAs(witness.Alias, final), Match(witness.Alias, witness.Expression)];
        if (container is not null)
        {
            parts.Add(ContainedIn(witness.Alias, container));
        }

        parts.AddRange(witness.Extras);
        parts.Add(index + 1 < chain.Count
            ? WitnessChain(chain, index + 1, anchor, final)
            : ContainedIn(final, witness.Alias));
        return $"EXISTS (SELECT 1 FROM dbo.Node AS {witness.Alias} WHERE {string.Join(" AND ", parts)})";
    }

    private string Subtree(AqlContainment containment, string? anchor, string? owner)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return containment switch
        {
            // Every EHR the FROM clause admits has a current, queryable status, so an anonymous one under EHR always holds.
            AqlClassExpression { RmType: "EHR_STATUS" } when owner is null => "1 = 1",
            AqlClassExpression { RmType: "EHR_STATUS" } => $"({StatusOf(owner)})",
            AqlClassExpression { RmType: "VERSION" or "VERSIONED_OBJECT" } x => ExistsVersion(x, owner),
            AqlClassExpression x => ExistsClass(x, anchor, owner),
            AqlContainmentAnd and => "(" + string.Join(" AND ", and.Operands.Select(o => Subtree(o, anchor, owner))) + ")",
            AqlContainmentOr or => "(" + string.Join(" OR ", or.Operands.Select(o => Subtree(o, anchor, owner))) + ")",
            _ => throw new AqlNotSupportedException("Unsupported containment."),
        };
    }

    private string ExistsVersion(AqlClassExpression x, string? owner)
    {
        string alias = NewAlias(x.RmType == "VERSION" ? "v" : "o");
        List<string> parts = [VersionRow(x, alias, owner)];
        if (x.Contains is { } contained)
        {
            parts.Add(Subtree(contained, anchor: null, owner: alias));
        }

        return $"EXISTS (SELECT 1 FROM {VersionTable(x)} AS {alias} WHERE {string.Join(" AND ", parts)})";
    }

    private string ExistsClass(AqlClassExpression x, string? anchor, string? owner)
    {
        string alias = NewAlias("x");
        string from = $"dbo.Node AS {alias}";
        List<string> parts = [Match(alias, x)];
        if (anchor is not null)
        {
            parts.Add(SameVersionAs(alias, anchor));
            parts.Add(ContainedIn(alias, anchor));
        }
        else if (owner is not null)
        {
            parts.Add(SameVersionAs(alias, owner));
        }
        else
        {
            string version = NewAlias("v");
            from += $" INNER JOIN dbo.ObjectVersion AS {version} ON {LatestLive(version, alias)}";
            parts.Add($"{InScope(alias)} AND {alias}.EhrId = {_ehr}.EhrId");
        }

        if (x.Contains is { } contained)
        {
            parts.Add(Subtree(contained, alias, owner: null));
        }

        return $"EXISTS (SELECT 1 FROM {from} WHERE {string.Join(" AND ", parts)})";
    }

    /// <summary>
    /// The class test of a stored node: its RM type, archetype id and standard predicate. Of the standard predicates
    /// only a COMPOSITION's version uid is lowered; any other is refused rather than dropped, which would widen the
    /// match (M1-F11).
    /// </summary>
    private string Match(string alias, AqlClassExpression x)
    {
        string text = $"{alias}.RmType = {Text(x.RmType)}";
        if (x.ArchetypeId is { } archetypeId)
        {
            string id = Text(NodeId(archetypeId, "archetype id"));
            text += $" AND {alias}.ArchetypeNodeId = {id} AND DATALENGTH({alias}.ArchetypeNodeId) = DATALENGTH({id})";
        }

        if (x.StandardPredicate is { } predicate)
        {
            if (x.RmType != "COMPOSITION" || !predicate.Comparisons.All(c => IsPath(c.Path, "uid", "value")))
            {
                throw new AqlNotSupportedException(
                    $"The standard predicate on {x.RmType} is not lowered to SQL; only COMPOSITION[uid/value ...] is.");
            }

            // A composition's uid is the id of the version it was stored as, which only the version row holds.
            string version = NewAlias("u");
            ValueRef uid = Stored($"{version}.VersionUid");
            IEnumerable<string> tests = predicate.Comparisons.Select(c => Compare(uid, c.Operator, Operand(c.Value)));
            text += $" AND EXISTS (SELECT 1 FROM dbo.ObjectVersion AS {version} WHERE {SameVersionAs(version, alias)} AND {string.Join(" AND ", tests)})";
        }

        return text;
    }

    private string SameVersionAs(string alias, string other) =>
        $"{InScope(alias)} AND {alias}.EhrId = {other}.EhrId AND {alias}.ObjectUid = {other}.ObjectUid AND {alias}.TrunkVersion = {other}.TrunkVersion";

    private static string ContainedIn(string alias, string ancestor) =>
        $"{alias}.AncestorPath LIKE {ancestor}.AncestorPath + '%' AND {alias}.Ordinal <> {ancestor}.Ordinal";

    private string LatestLive(string version, string node) =>
        $"{InScope(version)} AND {version}.EhrId = {node}.EhrId AND {version}.ObjectUid = {node}.ObjectUid AND {version}.TrunkVersion = {node}.TrunkVersion AND {version}.IsLatest = 1 AND {version}.DataJson IS NOT NULL";

    /// <summary>
    /// The tenant of a joined Node, ObjectVersion or VersionedObject row and, when the root names one EHR by a GUID,
    /// that EHR's id as the bound parameter itself. The parameter restates what the row's chain of EhrId equalities
    /// already implies, so it never changes which rows match; it gives every source a (TenantId, EhrId) seek on its
    /// clustered or parent index, which SQL Server does not reliably derive through an outer join or a correlated
    /// EXISTS. Leaving it out when there is no such root keeps other statements, and their cached plans, unchanged.
    /// </summary>
    private string InScope(string alias) => _ehrIdParameter is null
        ? $"{alias}.TenantId = @tenantId"
        : $"{alias}.TenantId = @tenantId AND {alias}.EhrId = {_ehrIdParameter}";

    private string NodeId(AqlOperand operand, string what)
    {
        string value = operand switch
        {
            AqlNodeId id => id.Value,
            AqlParameter parameter => AqlScalar.FromParameter(parameter.Name, _arguments) is AqlScalar.TextValue text
                ? text.Value
                : throw new AqlNotSupportedException($"The {what} parameter ${parameter.Name} must be a string."),
            _ => throw new AqlNotSupportedException($"The {what} must be an id or a parameter."),
        };

        return SqlArchetypeNodeId.IsValid(value)
            ? value
            : throw new AqlNotSupportedException($"The {what} is not a valid archetype node id.");
    }

    // ----- EHR ------------------------------------------------------------------------------------------------

    private string EhrIdPredicate(AqlEhrIdPredicate predicate)
    {
        EnsureEhrIdPath(predicate.Path.Segments.Select(s => (s.Attribute, s.Predicate)).ToList());
        _ehrIdParameter = EhrIdParameter(Operand(predicate.Value));
        return _ehrIdParameter is null ? "1 = 0" : $"{_ehr}.EhrId = {_ehrIdParameter}";
    }

    private static void EnsureEhrIdPath(IReadOnlyList<(string Attribute, AqlPredicate? Predicate)> segments)
    {
        if (segments is not [("ehr_id", null), ("value", null)])
        {
            string first = segments.Count > 0 ? segments[0].Attribute : "(none)";
            throw new AqlNotSupportedException($"The EHR attribute '{first}' is not supported; only ehr_id/value is.");
        }
    }

    private string EhrIdComparison(AqlScalar scalar, AqlComparisonOperator op)
    {
        if (op is not (AqlComparisonOperator.Equal or AqlComparisonOperator.NotEqual))
        {
            throw new AqlNotSupportedException(EhrIdSupport);
        }

        bool equal = op == AqlComparisonOperator.Equal;
        return EhrIdParameter(scalar) is { } name
            ? $"{_ehr}.EhrId {(equal ? "=" : "<>")} {name}"
            : equal ? "1 = 0" : "1 = 1";
    }

    /// <summary>
    /// Binds an EHR id as a uniqueidentifier, or returns null for an id that is not a GUID and so names no EHR: = then
    /// matches nothing and != every EHR.
    /// </summary>
    private string? EhrIdParameter(AqlScalar scalar)
    {
        if (scalar is not AqlScalar.TextValue text)
        {
            throw new AqlNotSupportedException(EhrIdSupport);
        }

        return Guid.TryParseExact(text.Value, "D", out Guid guid)
            ? AddParameter(n => SqlParameters.UniqueIdentifier(n, guid))
            : null;
    }

    /// <summary>True for exactly <c>e/ehr_id/value</c>, which compares as a GUID rather than as text.</summary>
    private bool IsEhrId(AqlIdentifiedPath path) =>
        Lookup(path.Variable).Kind == VariableKind.Ehr && IsPath(path.Path, "ehr_id", "value");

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
    /// Maps a path on an EHR, EHR_STATUS, VERSION or VERSIONED_OBJECT variable to the stored column that holds it, or
    /// to a scalar inside the version's commit audit or the status document. Only what the store keeps verbatim is
    /// mapped; anything else is refused by name rather than synthesized.
    /// </summary>
    private MetadataValue Metadata(VariableKind kind, string alias, string variable, AqlPath? path)
    {
        string what = kind switch
        {
            VariableKind.Ehr => "EHR",
            VariableKind.EhrStatus => "EHR_STATUS",
            VariableKind.Version => "VERSION",
            _ => "VERSIONED_OBJECT",
        };
        if (path is null)
        {
            throw new AqlNotSupportedException(kind switch
            {
                VariableKind.Ehr => "The EHR variable cannot be selected as a whole; select ehr_id/value.",
                VariableKind.EhrStatus => StatusWhole,
                _ => $"The {what} variable {variable} cannot be selected as a whole; select a metadata path such as {variable}/uid/value.",
            });
        }

        if (path.Segments.Any(s => s.Predicate is not null))
        {
            throw new AqlNotSupportedException($"The {what} path {path} has a predicate, which is not supported on version metadata.");
        }

        MetadataColumn Column(ValueRef reference) => new(reference);

        switch (kind)
        {
            case VariableKind.Ehr when path.Segments[0].Attribute == "ehr_status":
                // The current status: the row the FROM clause joins to gate the EHR.
                return StatusValue(_status, [.. path.Segments.Skip(1).Select(s => s.Attribute)]);
            case VariableKind.EhrStatus:
                return StatusValue(alias, [.. path.Segments.Select(s => s.Attribute)]);
            case VariableKind.Ehr when IsPath(path, "ehr_id", "value"):
                return Column(EhrIdValue());
            case VariableKind.Ehr when IsPath(path, "system_id", "value"):
                return Column(Stored($"{alias}.SystemId"));
            case VariableKind.Ehr when IsPath(path, "time_created", "value"):
                return Column(StoredInstant($"{alias}.TimeCreated"));
            case VariableKind.Ehr when IsPath(path, "time_created"):
                // The whole DV_DATE_TIME, as canonical JSON; its fixed-width UTC value orders chronologically as text.
                string created = $"{alias}.TimeCreated";
                return Column(new ValueRef(
                    $"CONCAT(N'{{\"_type\":\"DV_DATE_TIME\",\"value\":\"', {UtcText(created)}, N'\"}}')",
                    $"CASE WHEN {created} IS NOT NULL THEN 5 END",
                    NoOwnerType,
                    ValueShape.Scalar,
                    null));
            case VariableKind.Ehr:
                throw new AqlNotSupportedException(
                    $"The EHR path {path} is not lowered to SQL; only ehr_id/value, system_id/value, time_created, time_created/value "
                    + "and the EHR_STATUS scalars under ehr_status are.");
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
                "The VERSION path commit_audit cannot be selected as a whole; select a value inside it such as commit_audit/time_committed/value.");
        }

        AqlRmPathType current = AqlRmPathType.Of(RmTypeRegistry.Get("AUDIT_DETAILS"));
        List<string> tail = [];
        bool bare = false;
        for (int i = 1; i < path.Segments.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            string attribute = path.Segments[i].Attribute;
            (AqlRmPathType next, bool multiple, _) = current.Advance(attribute, predicated: false);
            if (multiple && i < path.Segments.Length - 1)
            {
                throw new AqlNotSupportedException($"'{attribute}' in the VERSION path {path} holds several values, which version metadata paths do not lower.");
            }

            tail.Add(attribute);
            bare = multiple || next.HasLocatable;
            current = next;
        }

        return new MetadataJson(alias, $"{alias}.AuditJson", tail, bare);
    }

    /// <summary>
    /// A scalar of the EHR_STATUS version row <paramref name="row"/>: its version uid column, or one of the fixed
    /// document scalars below. An exact allowlist rather than RM typing: other_details is archetyped content the store
    /// does not shred, and a whole object would need the RM serializer, so both are refused rather than approximated.
    /// </summary>
    private static MetadataValue StatusValue(string row, string[] attributes)
    {
        if (attributes.Length == 0)
        {
            throw new AqlNotSupportedException(StatusWhole);
        }

        if (attributes is ["uid", "value"])
        {
            return new MetadataColumn(Stored($"{row}.VersionUid"));
        }

        if (StatusScalars.Any(scalar => scalar.AsSpan().SequenceEqual(attributes)))
        {
            return new MetadataJson(row, $"{row}.DataJson", attributes, Bare: false);
        }

        throw new AqlNotSupportedException(
            $"The EHR_STATUS path {string.Join('/', attributes)} is not lowered to SQL; only uid/value, "
            + string.Join(", ", StatusScalars.Select(scalar => string.Join('/', scalar))) + " are.");
    }

    /// <summary>One comparison of a VERSION or VERSIONED_OBJECT standard predicate, as a test of the row <paramref name="alias"/>.</summary>
    private string MetadataTest(VariableKind kind, string alias, AqlPredicateComparison comparison)
    {
        MetadataValue value = Metadata(kind, alias, alias, comparison.Path);
        AqlScalar scalar = Operand(comparison.Value);
        if (value is MetadataColumn column)
        {
            return Compare(column.Reference, comparison.Operator, scalar);
        }

        var document = (MetadataJson)value;
        string json = NewAlias("j");
        var reference = new ValueRef($"{json}.v", $"{json}.t", $"{json}.r", ValueShape.Scalar, null);
        return $"EXISTS (SELECT 1 FROM ({JsonScalarSelect(document.Document, document.Tail)}) AS {json} "
            + $"WHERE {Compare(reference, comparison.Operator, scalar)})";
    }

    private static ValueRef Stored(string column) =>
        new(column, $"CASE WHEN {column} IS NOT NULL THEN 1 END", NoOwnerType, ValueShape.Scalar, null);

    /// <summary>A stored UTC <c>datetime2</c> as the DV_DATE_TIME text the store commits, to the millisecond.</summary>
    private static ValueRef StoredInstant(string column) =>
        new(UtcText(column), $"CASE WHEN {column} IS NOT NULL THEN 1 END", DateTimeType, ValueShape.Scalar, null);

    private static string UtcText(string column) =>
        $"(CONVERT(nvarchar(19), {column}, 126) + N'.' + RIGHT(N'00' + CONVERT(nvarchar(3), DATEPART(millisecond, {column})), 3) + N'+00:00')";

    // ----- Paths ----------------------------------------------------------------------------------------------

    private Variable Lookup(string name)
    {
        if (!_variables.TryGetValue(name, out Variable? variable))
        {
            throw new AqlNotSupportedException($"The variable {name} is not declared in FROM.");
        }

        if (variable.InsideOr)
        {
            throw new AqlNotSupportedException(
                $"The variable {name} is declared inside an OR containment branch and cannot be referenced: an OR only qualifies its parent.");
        }

        return variable;
    }

    private ValueRef Resolve(AqlIdentifiedPath path)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        RejectVariablePredicate(path);
        Variable variable = Lookup(path.Variable);
        if (variable.Kind != VariableKind.Node)
        {
            MetadataValue value = Metadata(variable.Kind, variable.Alias, path.Variable, path.Path);
            if (value is MetadataColumn column)
            {
                return column.Reference;
            }

            var document = (MetadataJson)value;
            ValueRef json = JsonScalar(document.Row, document.Document, document.Tail);
            return document.Bare ? json with { Shape = ValueShape.Bare } : json;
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
        AqlRmPathType current = AqlRmPathType.Of(variable.Type!);
        bool bare = false;
        for (int i = 0; i < segments.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            AqlPathSegment segment = segments[i];
            (AqlRmPathType next, bool multiple, bool mayMultiply) = current.Advance(segment.Attribute, segment.Predicate is not null);
            if (segment.Predicate is { } predicate)
            {
                node = Chain(node, pendingRelative + "/" + segment.Attribute + "[" + PredicateNodeId(segment, predicate) + "]", multiple);
                pendingRelative = string.Empty;
                if (_leaf is null && mayMultiply)
                {
                    // Skip singular joins when checking the grain: two multiplying children of the same
                    // repeating ancestor (or FROM binding) would form a Cartesian product.
                    if (!_projectedRepeatedChildren.TryAdd(repeatedParent, node) && _projectedRepeatedChildren[repeatedParent] != node)
                    {
                        throw new AqlNotSupportedException($"Independent projected path fan-out from variable {path.Variable} is not supported.");
                    }

                    repeatedParent = node;
                }
            }
            else
            {
                if (i < segments.Length - 1 && multiple)
                {
                    throw new AqlNotSupportedException(
                        $"'{segment.Attribute}' holds several values; select one with an archetype node id predicate such as {segment.Attribute}[at0001], which names each occurrence.");
                }

                if (i < lastPredicated)
                {
                    if (next.IsOpen || next.HasLocatable)
                    {
                        throw new AqlNotSupportedException(
                            $"'{segment.Attribute}' is a locatable step followed by a predicated step; it needs its own archetype node id predicate.");
                    }

                    pendingRelative += "/" + segment.Attribute;
                }
                else
                {
                    tail.Add(segment.Attribute);
                    bare = multiple || next.HasLocatable;
                }
            }

            current = next;
        }

        if (tail.Count == 0)
        {
            return WholeNode(node);
        }

        ValueRef scalar = JsonScalar(node, $"{node}.JsonFragment", tail);
        return bare ? scalar with { Shape = ValueShape.Bare } : scalar;
    }

    private static ValueRef WholeNode(string node) => new(
        $"{node}.JsonFragment",
        $"CASE WHEN {node}.Ordinal IS NULL THEN NULL ELSE 5 END",
        NoOwnerType,
        ValueShape.Node,
        $"CONCAT({node}.EhrId, N'/', {node}.ObjectUid, N'/', {node}.TrunkVersion, N'/', {node}.Ordinal)");

    /// <summary>
    /// Resolves a path that is selected or ordered on. A bare object (a whole node, a repeated attribute or a locatable
    /// attribute) is refused: its JSON is not a value a row can be compared or ordered by.
    /// </summary>
    private ValueRef Projected(AqlIdentifiedPath path)
    {
        ValueRef reference = Resolve(path);
        return reference.Shape == ValueShape.Scalar ? reference : throw BareObject(path);
    }

    private static AqlNotSupportedException BareObject(AqlIdentifiedPath path) =>
        new($"{path.Variable}{(path.Path is null ? string.Empty : "/" + path.Path)} is a bare object (a whole node, a repeated attribute or a locatable attribute) and cannot be selected, ordered or aggregated; "
            + $"select a scalar or data value path such as {path.Variable}/name/value.");

    private string PredicateNodeId(AqlPathSegment segment, AqlPredicate predicate)
    {
        if (predicate.ArchetypeNodeId is null || predicate.NameValue is not null || predicate.Comparisons.Length > 0)
        {
            throw new AqlNotSupportedException(
                $"The predicate on '{segment.Attribute}' is not supported; only a plain archetype node id predicate such as [at0001] is.");
        }

        return NodeId(predicate.ArchetypeNodeId, "node id predicate");
    }

    private string Chain(string parent, string relative, bool repeated)
    {
        string key = parent + "\0" + relative;
        if (_chains.TryGetValue(key, out string? existing))
        {
            return existing;
        }

        if (_leaf is { } leaf)
        {
            if (!leaf.Chains.TryGetValue(key, out existing))
            {
                existing = NewAlias("k");
                leaf.Joins.Add((existing, ChainJoin(existing, parent, relative)));
                leaf.Chains[key] = existing;
                leaf.Aliases.Add(existing);
                _logical[existing] = LogicalOf(parent) + "\0" + relative;
                if (repeated)
                {
                    _repeated.Add(existing);
                }
            }

            Touch(existing);
            return existing;
        }

        string alias = NewAlias("k");
        _joins.Add(ChainJoin(alias, parent, relative));
        _orderNodes.Add(NodeKey(alias));
        _chains[key] = alias;
        return alias;
    }

    private string ChainJoin(string alias, string parent, string relative) =>
        $"LEFT JOIN dbo.Node AS {alias} ON {SameVersionAs(alias, parent)} AND {alias}.ParentOrdinal = {parent}.Ordinal "
        + $"AND {alias}.ArchetypePath = CASE WHEN {parent}.ParentOrdinal IS NULL THEN N'' ELSE {parent}.ArchetypePath END + {Text(relative)}";

    /// <summary>
    /// Resolves every projected path before the WHERE clause, so the chains it joins are the shared ones that WHERE
    /// leaves then reuse. Assemble resolves the same paths again and finds them cached.
    /// </summary>
    private void JoinProjectedChains()
    {
        foreach (AqlColumn column in _query.Select.Columns)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            switch (column.Expression)
            {
                case AqlAggregate { Function: AqlAggregateFunction.Count, Argument: { } argument }:
                    CountArgument(argument);
                    break;
                case AqlAggregate { Argument: { } argument }:
                    Resolve(argument);
                    break;
                case AqlIdentifiedPath path:
                    Projected(path);
                    break;
                case AqlFunctionCall call:
                    JoinCallPaths(call);
                    break;
            }
        }

        if (!_query.Select.Distinct)
        {
            foreach (AqlOrderBy order in _query.OrderBy)
            {
                Projected(order.Path);
            }
        }
    }

    /// <summary>
    /// Compiles one WHERE leaf as "some occurrence satisfies the test". The chains it joins beyond the projected ones
    /// live in a correlated <c>EXISTS</c>, over a single dummy row so an absent chain still yields one null row to
    /// test, and never add rows to the result.
    /// </summary>
    private string Leaf(Func<string> test)
    {
        var scope = new LeafScope();
        OperandTrace? outer = _trace;
        var trace = new OperandTrace();
        _leaf = scope;
        _trace = trace;
        string text;
        try
        {
            text = test();
        }
        finally
        {
            _leaf = null;
            _trace = outer;
        }

        outer?.Keys.UnionWith(trace.Keys);
        return Witnessed(scope, trace.Aliases, text);
    }

    private string Witnessed(LeafScope scope, HashSet<string> aliases, string text)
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
            : $"EXISTS (SELECT 1 FROM (SELECT 1 AS o) AS {NewAlias("g")}{string.Concat(joins)} WHERE {text})";
    }

    /// <summary>
    /// The scalar at <paramref name="tail"/> inside <paramref name="json"/>, which belongs to the row
    /// <paramref name="row"/>: a node's fragment or a version's commit audit.
    /// </summary>
    private ValueRef JsonScalar(string row, string json, IReadOnlyList<string> tail)
    {
        string key = json + "\0" + string.Join('.', tail);
        if (_scalars.TryGetValue(key, out ValueRef? existing))
        {
            return existing;
        }

        if (_leaf is { } scope && scope.Scalars.TryGetValue(key, out (ValueRef Reference, string Alias) hit))
        {
            Touch(hit.Alias);
            return hit.Reference;
        }

        string alias = NewAlias("a");
        string join = $"OUTER APPLY ({JsonScalarSelect(json, tail)}) AS {alias}";
        var reference = new ValueRef($"{alias}.v", $"{alias}.t", $"{alias}.r", ValueShape.Scalar, null);

        // A scalar reads one row's JSON and yields at most one row, so it only belongs to a leaf when its row does.
        if (_leaf is { } leaf && leaf.Aliases.Contains(row))
        {
            leaf.Joins.Add((alias, join));
            leaf.Scalars[key] = (reference, alias);
            Touch(alias);
        }
        else
        {
            _joins.Add(join);
            _scalars[key] = reference;
        }

        return reference;
    }

    /// <summary>The value (v), JSON type (t) and owner RM type (r) at <paramref name="tail"/>; every key is a bound parameter.</summary>
    private string JsonScalarSelect(string json, IReadOnlyList<string> tail)
    {
        string parent = "$" + string.Concat(tail.Take(tail.Count - 1).Select(attribute => "." + attribute));

        // The RM type of the value's owner tells a date-time from a free string; only a "value" attribute has one.
        string owner = tail[^1] == "value" ? $"JSON_VALUE({json}, {Text(parent + "._type")})" : NoOwnerType;
        return $"SELECT j.[value] AS v, j.[type] AS t, {owner} AS r FROM OPENJSON({json}, {Text(parent)}) AS j "
            + $"WHERE j.[key] COLLATE {Bin2} = {Text(tail[^1])}";
    }

    // ----- Conditions -----------------------------------------------------------------------------------------

    private AqlScalar Operand(AqlOperand operand) => operand switch
    {
        AqlLiteral literal => AqlScalar.FromLiteral(literal),
        AqlParameter parameter => AqlScalar.FromParameter(parameter.Name, _arguments),
        AqlIdentifiedPath => throw new AqlNotSupportedException("Comparing a path with another path is not supported; compare a path with a literal or a parameter."),
        _ => throw new AqlNotSupportedException($"The operand {operand} is not supported."),
    };

    private string Condition(AqlCondition condition)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        return condition switch
        {
            AqlAnd and => Conjunction(and),
            AqlOr or => "(" + string.Join(" OR ", or.Operands.Select(Condition)) + ")",
            AqlNot not => "(NOT " + Condition(not.Operand) + ")",
            _ => Leaf(() => LeafTest(condition)),
        };
    }

    /// <summary>The unwrapped test of one leaf condition, over whatever scope is current.</summary>
    private string LeafTest(AqlCondition condition) => condition switch
    {
        AqlExists exists => Exists(exists.Path),
        AqlComparison comparison => Comparison(comparison.Left, comparison.Operator, Operand(comparison.Right)),
        AqlLike like => Like(like),
        AqlMatches matches => Matches(matches),
        AqlFunctionComparison comparison => FunctionComparison(comparison),
        _ => throw new AqlNotSupportedException($"The condition {condition} is not supported."),
    };

    private string Matches(AqlMatches matches)
    {
        List<string> tests = [];
        foreach (AqlOperand value in matches.Values)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            tests.Add(Comparison(matches.Left, AqlComparisonOperator.Equal, Operand(value)));
        }

        return "(" + string.Join(" OR ", tests) + ")";
    }

    private static string Flag(string predicate) => $"(CASE WHEN {predicate} THEN 1 ELSE 0 END = 1)";

    private string Exists(AqlIdentifiedPath path)
    {
        ValueRef reference = Resolve(path);
        return Flag($"{reference.T} IS NOT NULL AND {reference.T} <> 0");
    }

    private string Comparison(AqlIdentifiedPath left, AqlComparisonOperator op, AqlScalar scalar)
    {
        ValueRef reference = Resolve(left);
        return IsEhrId(left) ? EhrIdComparison(scalar, op) : Compare(reference, op, scalar);
    }

    private string Compare(ValueRef reference, AqlComparisonOperator op, AqlScalar scalar)
    {
        string test = scalar switch
        {
            AqlScalar.NumberValue number =>
                $"{reference.T} = 2 AND {ExactNumber(reference)} {Symbol(op)} {Decimal(number.Value)}",
            AqlScalar.BooleanValue boolean when op is AqlComparisonOperator.Equal or AqlComparisonOperator.NotEqual =>
                $"{reference.T} = 3 AND {reference.V} {Symbol(op)} {Text(boolean.Value ? "true" : "false")}",
            AqlScalar.BooleanValue => throw new AqlNotSupportedException("A boolean can only be compared with = or !=."),
            AqlScalar.TextValue text => TextComparison(reference, op, Text(text.Value)),
            AqlScalar.InstantValue instant =>
                $"(CASE WHEN {reference.T} = 1 AND {IsInstantType(reference)} THEN {ExactStoredInstant(reference.V)} END) "
                + $"{Symbol(op)} {Instant(instant.Value)}",
            _ => throw new AqlNotSupportedException("Unsupported comparison operand."),
        };
        return Flag(test);
    }

    private static string TextComparison(ValueRef reference, AqlComparisonOperator op, string parameter)
    {
        string v = reference.V;
        string equal = $"{v} COLLATE {Bin2} = {parameter} COLLATE {Bin2} AND DATALENGTH({v}) = DATALENGTH({parameter})";
        string body = op switch
        {
            AqlComparisonOperator.Equal => equal,
            AqlComparisonOperator.NotEqual => $"NOT ({equal})",
            _ => $"{TextKey(v)} {Symbol(op)} {TextKey(parameter)}",
        };
        return $"{reference.T} = 1 AND {body}";
    }

    private static string OffsetShape(string v) =>
        $"({v} COLLATE {Bin2} LIKE N'%Z' OR {v} COLLATE {Bin2} LIKE N'%+[0-9][0-9]:[0-9][0-9]' OR {v} COLLATE {Bin2} LIKE N'%-[0-9][0-9]:[0-9][0-9]')";

    private string Like(AqlLike like)
    {
        string pattern = like.Pattern switch
        {
            AqlStringLiteral literal => literal.Value,
            AqlParameter parameter when AqlScalar.FromParameter(parameter.Name, _arguments) is AqlScalar.TextValue text => text.Value,
            _ => throw new AqlNotSupportedException("A LIKE pattern must be a string literal or a string parameter."),
        };
        CheckLikePatternLength(pattern.Length);

        if (IsEhrId(like.Left))
        {
            throw new AqlNotSupportedException("LIKE on the EHR id is not supported.");
        }

        ValueRef reference = Resolve(like.Left);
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
        return Flag($"{reference.T} = 1 AND {reference.V} COLLATE {Bin2} LIKE {Text(translated.ToString())} COLLATE {Bin2} ESCAPE N'\\'");
    }

    private static void CheckLikePatternLength(int codeUnits)
    {
        if (codeUnits > MaxLikePatternCodeUnits)
        {
            throw new AqlNotSupportedException($"A LIKE pattern must fit {MaxLikePatternCodeUnits} UTF-16 code units after translation.");
        }
    }

    // ----- Projection, ordering and assembly -------------------------------------------------------------------

    private CompiledAqlQuery Assemble(long skip, long take, NumericCount? numericCount)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        AqlColumn[] columns = [.. _query.Select.Columns];
        bool aggregate = columns.Any(c => c.Expression is AqlAggregate);
        bool backward = TopIsBackward();
        if (aggregate && columns.Any(c => c.Expression is AqlIdentifiedPath or AqlFunctionCall))
        {
            throw new AqlNotSupportedException("Mixing an aggregate with a path or function column is not supported (there is no GROUP BY); select only aggregates and literals, or only paths, functions and literals.");
        }

        if (aggregate && !_query.OrderBy.IsDefaultOrEmpty)
        {
            throw new AqlNotSupportedException("ORDER BY cannot be combined with aggregate columns, which return one row.");
        }

        var resultColumns = new List<AqlResultColumn>();
        var projections = new List<AqlProjection>();
        var select = new List<string>();
        var selectedPaths = new List<(string Key, ValueRef Reference)>();

        // Each non-aggregate column in order: a selected path's index, or a literal's bound parameter.
        var outputs = new List<(int Path, string? Literal)>();
        for (int i = 0; i < columns.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            AqlColumn column = columns[i];
            string name = column.Alias ?? "#" + i.ToString(CultureInfo.InvariantCulture);
            switch (column.Expression)
            {
                case AqlAggregate function:
                    resultColumns.Add(new AqlResultColumn(name, null));
                    projections.Add(Aggregate(function, select));
                    break;
                case AqlLiteral literal:
                    string parameter = LiteralColumn(literal);
                    resultColumns.Add(new AqlResultColumn(name, null));
                    projections.Add(new AqlProjection(AqlProjectionKind.Literal, string.Empty));
                    if (aggregate)
                    {
                        select.Add($"{parameter} AS l{outputs.Count.ToString(CultureInfo.InvariantCulture)}");
                    }

                    outputs.Add((-1, parameter));
                    break;
                case AqlFunctionCall call:
                    ValueRef result = FunctionColumn(call);
                    resultColumns.Add(new AqlResultColumn(name, null));
                    projections.Add(new AqlProjection(AqlProjectionKind.Scalar, string.Empty));
                    outputs.Add((selectedPaths.Count, null));
                    selectedPaths.Add(("#fn" + i.ToString(CultureInfo.InvariantCulture), result));
                    break;
                default:
                    var path = (AqlIdentifiedPath)column.Expression;
                    ValueRef reference = Projected(path);
                    resultColumns.Add(new AqlResultColumn(name, path.Path is null ? null : "/" + path.Path));
                    projections.Add(new AqlProjection(AqlProjectionKind.Scalar, string.Empty));
                    outputs.Add((selectedPaths.Count, null));
                    selectedPaths.Add((PathKey(path), reference));
                    break;
            }
        }

        // Built last: resolving ORDER BY paths below can still add joins.
        string QueryableEhrs() => $"dbo.Ehr AS {_ehr} INNER JOIN dbo.ObjectVersion AS {_status} ON {InScope(_status)} "
            + $"AND {_status}.EhrId = {_ehr}.EhrId AND {_status}.ObjectUid = {_ehr}.EhrStatusUid AND {_status}.IsLatest = 1 "
            + $"AND JSON_VALUE({_status}.DataJson, '$.is_queryable') = 'true'";

        string FromClause() => QueryableEhrs() + string.Concat(_joins.Select(j => " " + j));

        if (aggregate)
        {
            string whereAggregate = string.Join(" AND ", _where);
            CompiledAqlQuery json = Finish(
                $"SELECT {string.Join(", ", select)} FROM {FromClause()} WHERE {whereAggregate}", resultColumns, projections, isAggregate: true);
            return numericCount is null ? json : NumericStatement(numericCount, json, QueryableEhrs());
        }

        bool distinct = _query.Select.Distinct;
        var orderKeys = new List<string>();
        var ordered = new HashSet<string>(StringComparer.Ordinal);

        // SQL rejects an expression listed twice, so a repeated ORDER BY path or tiebreaker keeps its first direction.
        void AddOrderKey(ValueRef reference, string? direction)
        {
            if (ordered.Add(reference.V + "|" + reference.T))
            {
                orderKeys.Add(direction is null ? TieBreakKey(reference) : OrderKey(reference, direction));
            }
        }

        ValueRef Distinct(int index) => new($"d.v{index}", $"d.t{index}", $"d.r{index}", ValueShape.Scalar, null);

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
                    throw new AqlNotSupportedException($"With DISTINCT, ORDER BY {order.Path} must be one of the selected paths.");
                }

                AddOrderKey(Distinct(index), direction);
            }
            else
            {
                AddOrderKey(Projected(order.Path), direction);
            }
        }

        string where = string.Join(" AND ", _where);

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
                inner.Add($"{reference.V} COLLATE {Bin2} AS v{i}, {reference.T} AS t{i}, MIN({reference.R}) AS r{i}");
                groups.Add($"{reference.V} COLLATE {Bin2}, {reference.T}, DATALENGTH({reference.V})");
                AddOrderKey(Distinct(i), null);
            }

            source = $"(SELECT {string.Join(", ", inner)} FROM {FromClause()} WHERE {where} GROUP BY {string.Join(", ", groups)}) AS d";
        }
        else
        {
            source = $"{FromClause()} WHERE {where}";
            orderKeys.Add($"{_ehr}.EhrId");
            foreach (string key in _orderNodes)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                orderKeys.Add(key);
            }
        }

        string keys = string.Join(", ", orderKeys);
        string selectList = string.Join(", ", list);
        if (!backward)
        {
            string hint = !distinct && SerialRowSelection() ? SerialHint : string.Empty;
            return Finish($"SELECT {selectList} FROM {source} ORDER BY {keys} {Paging(skip, take)}{hint}", resultColumns, projections, isAggregate: false);
        }

        // TOP n BACKWARD is the last n rows of the complete stable order, returned in that order: number the rows
        // once, keep the tail, and page within it. The executor's skip and take already slice the n-row window.
        string count = AddParameter(n => SqlParameters.BigInt(n, _query.Select.Top!.Count));
        return Finish(
            $"SELECT {string.Join(", ", names)} FROM (SELECT {selectList}, ROW_NUMBER() OVER (ORDER BY {keys}) AS rn, COUNT_BIG(*) OVER () AS rc "
            + $"FROM {source}) AS b WHERE b.rn > b.rc - {count} ORDER BY b.rn {Paging(skip, take)}",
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
                    "TOP BACKWARD needs ORDER BY: without an order there are no last rows to take.");
            case AqlTopDirection.Backward:
                return true;
            default:
                throw new AqlNotSupportedException($"The TOP direction {direction} is not supported.");
        }
    }

    /// <summary>The statement-local hint an eligible scoped row selection ends in; see <see cref="SerialRowSelection"/>.</summary>
    private const string SerialHint = " OPTION (MAXDOP 1)";

    /// <summary>
    /// True when an ordinary forward row selection is confined to one EHR the root named by a valid GUID and joins at
    /// least one stored row chain (a node or VERSION row, so not an EHR or EHR_STATUS scalar), over current versions
    /// only. For one EHR those joins are a short run of index seeks that the optimizer otherwise spreads over parallel
    /// operators on poor row estimates; a serial plan avoids that exchange cost. Aggregates, DISTINCT and BACKWARD are
    /// excluded by the caller, and a population or a version history is left to the optimizer, which may do better
    /// in parallel. The hint is a constant, so it changes neither the rows nor the plan-cache key by EHR.
    /// </summary>
    private bool SerialRowSelection() =>
        _ehrIdParameter is not null && _orderNodes.Count > 0 && !SelectsAcrossVersions(_query.From.Contains);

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

    private string Paging(long skip, long take) =>
        $"OFFSET {AddParameter(n => SqlParameters.BigInt(n, skip))} ROWS FETCH NEXT {AddParameter(n => SqlParameters.BigInt(n, take))} ROWS ONLY";

    /// <summary>
    /// Binds a SELECT literal as a typed parameter; a string is returned exactly as written, whatever it looks like,
    /// and a real must be exact in <c>decimal(38,18)</c>, as it would be to compare.
    /// </summary>
    private string LiteralColumn(AqlLiteral literal) => literal switch
    {
        AqlStringLiteral text => Text(text.Value),
        AqlIntegerLiteral integer => AddParameter(n => SqlParameters.BigInt(n, integer.Value)),
        AqlRealLiteral real => Decimal(((AqlScalar.NumberValue)AqlScalar.FromLiteral(real)).Value),
        AqlBooleanLiteral boolean => Bit(boolean.Value),
        AqlNullLiteral => AddParameter(n => SqlParameters.NVarCharMax(n, null)),
        _ => throw new AqlNotSupportedException($"The literal {literal} cannot be selected."),
    };

    private CompiledAqlQuery Finish(string sql, List<AqlResultColumn> columns, List<AqlProjection> projections, bool isAggregate) =>
        new(sql, _parameters, columns, projections, isAggregate);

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
                $"A predicate on the variable {path.Variable} is not supported; put supported root constraints in the FROM class expression.");
        }
    }

    /// <summary>
    /// Lowers one aggregate column into <paramref name="select"/> through an explicit mapping per function, so no
    /// function is ever emitted as another (M1-F8).
    /// </summary>
    private AqlProjection Aggregate(AqlAggregate function, List<string> select) => function.Function switch
    {
        AqlAggregateFunction.Count => Count(function, select),
        AqlAggregateFunction.Min => Extreme(function.Argument!, "MIN", select),
        AqlAggregateFunction.Max => Extreme(function.Argument!, "MAX", select),
        AqlAggregateFunction.Sum => Total(function.Argument!, AqlProjectionKind.Sum, "SUM", select),
        AqlAggregateFunction.Avg => Total(function.Argument!, AqlProjectionKind.Average, "AVG", select),
        _ => throw new AqlNotSupportedException($"The aggregate function {function.Function} is not supported."),
    };

    private AqlProjection Count(AqlAggregate function, List<string> select)
    {
        if (function.Argument is null)
        {
            select.Add("COUNT_BIG(*)");
            return new AqlProjection(AqlProjectionKind.Count, "COUNT");
        }

        ValueRef reference = CountArgument(function.Argument);
        string present = $"{reference.T} IS NOT NULL AND {reference.T} <> 0";
        string distinctKey = reference.NodeKey ?? $"CONCAT({reference.T}, N':', DATALENGTH({reference.V}), N':', {reference.V} COLLATE {Bin2})";
        select.Add(function.Distinct
            ? $"COUNT_BIG(DISTINCT CASE WHEN {present} THEN {distinctKey} END)"
            : $"COUNT_BIG(CASE WHEN {present} THEN 1 END)");
        return new AqlProjection(AqlProjectionKind.Count, "COUNT");
    }

    private ValueRef AggregatedScalar(AqlIdentifiedPath argument, string name)
    {
        ValueRef target = Resolve(argument);
        if (target.Shape != ValueShape.Scalar)
        {
            throw new AqlNotSupportedException($"{name} of a bare object is not supported. " + BareObject(argument).Message);
        }

        if (IsEhrId(argument))
        {
            throw new AqlNotSupportedException($"{name} of the EHR is not supported; select a scalar path such as {argument.Variable}/ehr_id/value.");
        }

        return target;
    }

    private AqlProjection Extreme(AqlIdentifiedPath argument, string name, List<string> select)
    {
        ValueRef target = AggregatedScalar(argument, name);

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
    private AqlProjection Total(AqlIdentifiedPath argument, AqlProjectionKind kind, string name, List<string> select)
    {
        ValueRef target = AggregatedScalar(argument, name);
        string number = ExactNumber(target);
        select.Add($"SUM(CONVERT(decimal(38, 0), ROUND({number}, 0, 1)))");
        select.Add($"SUM(CONVERT({NumberText}, {number} % 1))");
        select.Add($"COUNT_BIG(CASE WHEN {target.T} = {JsonNumber} THEN 1 END)");
        select.Add($"COUNT_BIG(CASE WHEN {target.T} IS NOT NULL AND {target.T} NOT IN (0, 2) THEN 1 END)");
        return new AqlProjection(kind, name);
    }

    private ValueRef CountArgument(AqlIdentifiedPath argument)
    {
        Variable variable = Lookup(argument.Variable);
        if (variable.Kind == VariableKind.Ehr && argument.Path is null && argument.Predicate is null)
        {
            return EhrIdValue();
        }

        ValueRef reference = Resolve(argument);
        return reference.Shape == ValueShape.Bare ? throw BareObject(argument) : reference;
    }

    // Keep the JSON type tag column-dependent: SQL disallows constant sort expressions and constant GROUP BY keys.
    private ValueRef EhrIdValue() => new(
        $"LOWER(CONVERT(nvarchar(36), {_ehr}.EhrId))",
        $"CASE WHEN {_ehr}.EhrId IS NOT NULL THEN 1 END",
        NoOwnerType,
        ValueShape.Scalar,
        null);

    // ----- Parameters and aliases ------------------------------------------------------------------------------

    private string NewAlias(string prefix) => prefix + (++_aliasCounter).ToString(CultureInfo.InvariantCulture);

    private string AddParameter(Func<string, SqlParameter> create)
    {
        if (_parameters.Count >= MaxParameters)
        {
            throw new AqlNotSupportedException($"The query needs more than {MaxParameters} bound values.");
        }

        string name = "@p" + _parameters.Count.ToString(CultureInfo.InvariantCulture);
        _parameters.Add(create(name));
        return name;
    }

    private string Text(string value) => AddParameter(n => SqlParameters.NVarCharMax(n, value));

    private string Bit(bool value) => AddParameter(n => new SqlParameter(n, SqlDbType.Bit) { Value = value });

    // Bound as a SqlDecimal already at scale 18: SqlClient rescales a System.Decimal in System.Decimal arithmetic,
    // which overflows for magnitudes of 1e10 and over, while every value in the domain fits decimal(38,18).
    private string Decimal(decimal value) =>
        AddParameter(n => new SqlParameter(n, SqlDbType.Decimal)
        {
            Precision = 38,
            Scale = 18,
            SqlValue = SqlDecimal.ConvertToPrecScale(new SqlDecimal(value), 38, 18),
        });

    private string Instant(DateTimeOffset value) =>
        AddParameter(n => new SqlParameter(n, SqlDbType.DateTimeOffset) { Scale = 7, Value = value });

    /// <summary>The joins of one scope of WHERE leaves, each keyed by the alias it defines, in the order they must run.</summary>
    private sealed class LeafScope
    {
        public List<(string Alias, string Sql)> Joins { get; } = [];

        public Dictionary<string, string> Chains { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, (ValueRef Reference, string Alias)> Scalars { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Aliases { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// What one condition touched in the scope it compiled in: the aliases it needs joined, and the repeated chains, by
    /// scope-independent identity, whose occurrence it tests.
    /// </summary>
    private sealed class OperandTrace
    {
        public HashSet<string> Aliases { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);
    }

    private enum ValueShape
    {
        /// <summary>A JSON value that can be compared, ordered and aggregated.</summary>
        Scalar,

        /// <summary>A whole node; it can be counted, but its JSON is not a value to select or order by.</summary>
        Node,

        /// <summary>A whole repeated or locatable attribute, which only EXISTS can test.</summary>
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
    }

    private sealed record Variable(string Alias, VariableKind Kind, bool InsideOr, RmTypeInfo? Type);

    private sealed record ValueRef(string V, string T, string R, ValueShape Shape, string? NodeKey);

    /// <summary>A metadata path's value: a stored column, or a scalar inside a version row's JSON document.</summary>
    private abstract record MetadataValue;

    private sealed record MetadataColumn(ValueRef Reference) : MetadataValue;

    /// <summary>
    /// The scalar at <paramref name="Tail"/> inside <paramref name="Document"/>, a JSON column of the row
    /// <paramref name="Row"/>; <paramref name="Bare"/> when it holds a repeated or locatable attribute.
    /// </summary>
    private sealed record MetadataJson(string Row, string Document, IReadOnlyList<string> Tail, bool Bare) : MetadataValue;

    private sealed class Witness(string alias, AqlClassExpression expression)
    {
        public string Alias { get; } = alias;

        public AqlClassExpression Expression { get; } = expression;

        public List<string> Extras { get; } = [];
    }
}
