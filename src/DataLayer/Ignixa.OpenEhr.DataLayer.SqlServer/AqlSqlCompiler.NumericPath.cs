// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

internal sealed partial class AqlSqlCompiler
{
    // Check the executing request, not a default assumed for a new (possibly pooled) connection. The database is found
    // by name: on Azure SQL Database, DB_ID() in a user database need not equal its database_id in sys.databases.
    internal const string SnapshotCapability =
        """
        SELECT 1 FROM sys.databases AS db
        WHERE db.name = DB_NAME() AND db.is_read_committed_snapshot_on = 1
          AND EXISTS (SELECT 1 FROM sys.dm_exec_sessions AS session
                      WHERE session.session_id = @@SPID AND session.transaction_isolation_level = 2)
        """;

    // Only after Resolve has validated the RM chain, bound its predicates and planned its WHERE-local EXISTS.
    // Every named step is exactly one LOCATABLE suffix. ELEMENT.value and magnitude are singular and neither
    // crosses another LOCATABLE. An open type or an unidentified step would not establish that correspondence.
    private NumericCount? NumericPopulation(LoweringState state)
    {
        if (_query.Select is not
            {
                Distinct: false, Top: null,
                Columns: [{ Expression: AqlAggregate { Function: AqlAggregateFunction.Count, Argument: null } }],
            }
            || !_query.OrderBy.IsDefaultOrEmpty
            || _query.From is not { RmType: "EHR", EhrId: null, Contains: AqlClassExpression composition }
            || composition is not
            {
                RmType: "COMPOSITION", Variable: not null, StandardPredicate: null, ArchetypeId: null,
                Contains: AqlClassExpression
                {
                    RmType: SqlNumericPathIndex.AnchorType, Variable: { } anchor,
                    ArchetypeId: AqlNodeId archetype, Contains: null,
                },
            }
            || _query.Where is not AqlComparison comparison
            || !string.Equals(comparison.Left.Variable, anchor, StringComparison.OrdinalIgnoreCase)
            || comparison.Left.Path?.Segments is not
            [
                { Attribute: "data", Predicate.ArchetypeNodeId: AqlNodeId data },
                { Attribute: "events", Predicate.ArchetypeNodeId: AqlNodeId events },
                { Attribute: "data", Predicate.ArchetypeNodeId: AqlNodeId tree },
                { Attribute: "items", Predicate.ArchetypeNodeId: AqlNodeId item },
                { Attribute: "value", Predicate: null },
                { Attribute: "magnitude", Predicate: null },
            ]
            || state.Repeated.Count == 0)
        {
            return null;
        }

        // The sole comparison is the only possible decimal binding. Never resolve an argument a second time.
        string? operand = DecimalOperand(state.Parameters.Select(p => (p.Name, p.Type)));
        if (operand is null)
        {
            return null;
        }

        string key = SqlNumericPathIndex.EncodePath(archetype.Value,
            [$"/data[{data.Value}]", $"/events[{events.Value}]", $"/data[{tree.Value}]", $"/items[{item.Value}]"],
            ["value", "magnitude"]);
        return new NumericCount(key, comparison.Operator, operand);
    }

    // Zero decimals leaves the JSON statement alone; more than one cannot name the comparison's operand, so refuse.
    internal static string? DecimalOperand(IEnumerable<(string Name, SqlDbType Type)> parameters)
    {
        string[] names = [.. parameters.Where(p => p.Type == SqlDbType.Decimal).Select(p => p.Name)];
        return names.Length switch
        {
            0 => null,
            1 => names[0],
            _ => throw new AqlNotSupportedException(AqlUnsupportedReason.Comparison, "The numeric population index needs exactly one decimal operand."),
        };
    }

    private CompiledAqlQuery NumericStatement(LoweringState state, NumericCount count, CompiledAqlQuery json, string queryableEhrs)
    {
        // A complete fact set proves the walk ran, not the grain of a named COMPOSITION join. Legacy
        // documents can have a nonmatching root or an extra COMPOSITION, and BIN2 equality accepts a
        // space-padded OBSERVATION which the exact extractor did not anchor. Rule those out even when
        // the dictionary has no hit. In an ordinary tree the one root contains every anchor, at any depth.
        // CASE over scalar subqueries lets SQL Server skip the entire original aggregate on the clean path.
        string sql = $"""
            WITH paths AS (
                SELECT p.PathId FROM dbo.NumericPath AS p
                WHERE p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', @numericPath)
                    AND p.Path COLLATE {Bin2} = @numericPath AND DATALENGTH(p.Path) = DATALENGTH(@numericPath)
            )
            SELECT CASE WHEN EXISTS ({SnapshotCapability})
              AND NOT EXISTS (
                SELECT 1 FROM dbo.ObjectVersion AS v
                JOIN dbo.VersionedObject AS vo ON vo.TenantId = @tenantId AND vo.EhrId = v.EhrId AND vo.ObjectUid = v.ObjectUid
                WHERE v.TenantId = @tenantId AND v.IsLatest = 1 AND v.DataJson IS NOT NULL
                  AND v.NumericFactsComplete = 0 AND vo.Kind = 1)
              AND NOT EXISTS (
                SELECT 1 FROM dbo.NumericFact AS m JOIN paths AS p ON p.PathId = m.PathId
                WHERE m.TenantId = @tenantId AND m.ExactValue IS NULL)
              AND NOT EXISTS (
                SELECT 1 FROM dbo.Node AS shape
                WHERE shape.TenantId = @tenantId AND (
                    (shape.Ordinal = 0 AND shape.RmType <> N'COMPOSITION')
                    OR (shape.Ordinal <> 0 AND shape.RmType = N'COMPOSITION')
                    OR (shape.RmType = N'OBSERVATION' AND DATALENGTH(shape.RmType) <> DATALENGTH(N'OBSERVATION'))))
            THEN (
                SELECT COUNT_BIG(*) FROM (
                    SELECT DISTINCT f.TenantId, f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal
                    FROM dbo.NumericFact AS f JOIN paths AS p ON p.PathId = f.PathId
                    WHERE f.TenantId = @tenantId AND f.ExactValue {Symbol(count.Operator)} {count.Operand}
                ) AS hits
                JOIN dbo.ObjectVersion AS live ON {LatestLive(state, "live", "hits")}
                JOIN ({queryableEhrs}) ON {_ehr}.TenantId = @tenantId AND {_ehr}.EhrId = hits.EhrId
            ) ELSE ({json.Sql}) END
            """;
        return json with
        {
            Sql = sql,
            Parameters = [.. json.Parameters, SqlParameters.NVarCharMax("@numericPath", count.Key)],
            JsonControl = json,
        };
    }

    private sealed record NumericCount(string Key, AqlComparisonOperator Operator, string Operand);
}
