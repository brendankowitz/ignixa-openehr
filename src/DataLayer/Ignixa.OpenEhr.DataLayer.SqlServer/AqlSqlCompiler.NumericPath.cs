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

    private CompiledAqlQuery NumericStatement(LoweringState state, NumericCount count, CompiledAqlQuery json)
    {
        // Three statements. The capability check is alone because the system views it reads would force the count
        // into a serial plan. The second makes every other check and the count from one snapshot; NULL means that a
        // check failed, since a count is never NULL. The JSON statement then answers from its own, later snapshot,
        // which is right whatever was committed in between: the answer is always wholly one statement's. A check
        // moved out of the second statement would break that.
        //
        // Facts prove the walk ran, not the grain of a named COMPOSITION join, so versions must be trusted, not just
        // complete (SqlNumericPathIndex.AnomalousShape). Ehr.IsQueryable is the latest EHR_STATUS's is_queryable.
        // The hash join keeps the optimizer from seeking the live version of each hit; it also fixes the join order.
        string sql = $"""
            DECLARE @snapshot bit = CASE WHEN EXISTS ({SnapshotCapability}) THEN 1 ELSE 0 END;
            DECLARE @count bigint;
            WITH paths AS (
                SELECT p.PathId FROM dbo.NumericPath AS p
                WHERE p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', @numericPath)
                    AND p.Path COLLATE {Bin2} = @numericPath AND DATALENGTH(p.Path) = DATALENGTH(@numericPath)
            )
            SELECT @count = CASE WHEN @snapshot = 1
              AND NOT EXISTS (
                SELECT 1 FROM dbo.ObjectVersion AS v
                JOIN dbo.VersionedObject AS vo ON vo.TenantId = @tenantId AND vo.EhrId = v.EhrId AND vo.ObjectUid = v.ObjectUid
                WHERE v.TenantId = @tenantId AND v.IsLatest = 1 AND v.DataJson IS NOT NULL
                  AND v.NumericFactsTrusted = 0 AND vo.Kind = 1)
              AND NOT EXISTS (
                SELECT 1 FROM dbo.NumericFact AS m JOIN paths AS p ON p.PathId = m.PathId
                WHERE m.TenantId = @tenantId AND m.ExactValue IS NULL)
            THEN (
                SELECT COALESCE(SUM(counted.Anchors), 0) FROM (
                    SELECT hits.EhrId, COUNT_BIG(*) AS Anchors FROM (
                        SELECT DISTINCT f.TenantId, f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal
                        FROM paths AS p JOIN dbo.NumericFact AS f ON f.PathId = p.PathId
                        WHERE f.TenantId = @tenantId AND f.ExactValue {Symbol(count.Operator)} {count.Operand}
                    ) AS hits
                    INNER HASH JOIN dbo.ObjectVersion AS live ON {LatestLive(state, "live", "hits")}
                    GROUP BY hits.EhrId
                ) AS counted
                JOIN dbo.Ehr AS {_ehr} ON {_ehr}.TenantId = @tenantId AND {_ehr}.EhrId = counted.EhrId AND {_ehr}.IsQueryable = 1
            ) END;
            IF @count IS NOT NULL SELECT @count ELSE {json.Sql};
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
