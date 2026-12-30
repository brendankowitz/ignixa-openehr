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
        // Four statements. The capability check is alone because the system views it reads would force the count into a
        // serial plan. The path's id is read alone because the optimizer estimates, and seeks, by a variable but not by
        // a value it has yet to look up. The third makes every check of the stored data and the count from one snapshot,
        // so it proves again that the id is the whole answer: the dictionary holds that one row for the path, or none
        // when there is no id. NULL means that a check failed, since a count is never NULL. The JSON statement then
        // answers from its own, later snapshot, which is right whatever was committed in between: the answer is always
        // wholly one statement's. A check moved out of the third statement would break that.
        //
        // Facts prove the walk ran, not the grain of a named COMPOSITION join, so a version that is not known to have
        // that grain stops the count (SqlNumericPathIndex.AnomalousShape). Ehr.IsQueryable is the latest EHR_STATUS's
        // is_queryable. The hash joins keep the optimizer from seeking the live version and the EHR of each hit, and
        // fix the join order: the live versions are the build side, whose size is known.
        //
        // RECOMPILE, because a plan compiled for a small tenant took 6.7 s on a tenant of 1,000,000 compositions. The index
        // is named because on one restored database the optimizer read the live versions through the clustered key instead
        // (1,048,448 reads, not 8,724); newer statistics did not help, and the cause is not known. The statement fails if
        // that index is dropped, disabled or renamed, or if its filter no longer matches LatestLive.
        const string Paths = $"""
            dbo.NumericPath AS p
                WHERE p.TenantId = @tenantId AND p.PathHash = HASHBYTES('SHA2_256', @numericPath)
                    AND p.Path COLLATE {Bin2} = @numericPath AND DATALENGTH(p.Path) = DATALENGTH(@numericPath)
            """;
        string sql = $"""
            DECLARE @snapshot bit = CASE WHEN EXISTS ({SnapshotCapability}) THEN 1 ELSE 0 END;
            DECLARE @path int = (SELECT MIN(p.PathId) FROM {Paths});
            DECLARE @count bigint;
            SELECT @count = CASE WHEN @snapshot = 1
              AND EXISTS (
                SELECT 1 FROM (SELECT MIN(p.PathId) AS First, MAX(p.PathId) AS Last FROM {Paths}) AS listed
                WHERE (listed.First = @path AND listed.Last = @path) OR (listed.First IS NULL AND @path IS NULL))
              AND NOT EXISTS (
                SELECT 1 FROM dbo.ObjectVersion AS v
                JOIN dbo.VersionedObject AS vo ON vo.TenantId = @tenantId AND vo.EhrId = v.EhrId AND vo.ObjectUid = v.ObjectUid
                WHERE v.TenantId = @tenantId AND v.IsLatest = 1 AND v.DataJson IS NOT NULL
                  AND v.NumericFactsTrusted = 0 AND vo.Kind = 1)
              AND NOT EXISTS (
                SELECT 1 FROM dbo.NumericFact AS m
                WHERE m.TenantId = @tenantId AND m.PathId = @path AND m.ExactValue IS NULL)
            THEN (
                SELECT COUNT_BIG(*)
                FROM dbo.Ehr AS {_ehr}
                INNER HASH JOIN (
                    SELECT live.EhrId
                    FROM dbo.ObjectVersion AS live WITH (INDEX(IX_ObjectVersion_LatestLive))
                    INNER HASH JOIN (
                        SELECT DISTINCT f.TenantId, f.EhrId, f.ObjectUid, f.TrunkVersion, f.AnchorOrdinal
                        FROM dbo.NumericFact AS f
                        WHERE f.TenantId = @tenantId AND f.PathId = @path AND f.ExactValue {Symbol(count.Operator)} {count.Operand}
                    ) AS hits ON {LatestLive(state, "live", "hits")}
                ) AS counted ON counted.EhrId = {_ehr}.EhrId
                WHERE {_ehr}.TenantId = @tenantId AND {_ehr}.IsQueryable = 1
            ) END OPTION (RECOMPILE);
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
