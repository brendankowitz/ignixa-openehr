// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Data;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

public sealed partial class SqlServerOpenEhrStore : IStoredQueryStore
{
    // The primary key makes a duplicate impossible, but the check-then-insert still runs under the tenant write lock
    // taken by RunInWriteTransactionAsync so a losing writer reports false instead of a key violation.
    private const string AddStoredQuerySql =
        """
        IF EXISTS (
            SELECT 1 FROM dbo.StoredQuery
            WHERE TenantId = @tenantId AND QualifiedName = @name AND Major = @major AND Minor = @minor AND Patch = @patch)
            SELECT CAST(0 AS bit);
        ELSE
        BEGIN
            INSERT INTO dbo.StoredQuery (TenantId, QualifiedName, Major, Minor, Patch, QueryType, Q, Saved)
            VALUES (@tenantId, @name, @major, @minor, @patch, @queryType, @q, @saved);
            SELECT CAST(1 AS bit);
        END;
        """;

    // A partial pattern selects by leading parts (a null part matches every value); the highest version wins. A name
    // holds no spaces, so '=' under BIN2, which ignores trailing spaces, is an exact name match here.
    private const string SelectStoredQuerySql =
        """
        SELECT TOP (1) QualifiedName, Major, Minor, Patch, QueryType, Q, Saved
        FROM dbo.StoredQuery
        WHERE TenantId = @tenantId AND QualifiedName = @name
            AND (@major IS NULL OR Major = @major)
            AND (@minor IS NULL OR Minor = @minor)
            AND (@patch IS NULL OR Patch = @patch)
        ORDER BY Major DESC, Minor DESC, Patch DESC;
        """;

    private const string SelectStoredQueriesColumns =
        """
        SELECT QualifiedName, Major, Minor, Patch, QueryType, Q, Saved
        FROM dbo.StoredQuery
        WHERE TenantId = @tenantId
        """;

    // BIN2 '=' ignores trailing spaces, so a pattern ending in spaces would match a shorter name; the byte-length
    // guards rule that out. LEFT compares characters, never wildcards, so '_', '%' and '[' in a pattern are literal.
    private const string SelectStoredQueriesByNameSql =
        SelectStoredQueriesColumns +
        " AND QualifiedName = @pattern AND DATALENGTH(QualifiedName) = DATALENGTH(@pattern);";

    private const string SelectStoredQueriesByPrefixSql =
        SelectStoredQueriesColumns +
        " AND DATALENGTH(QualifiedName) >= DATALENGTH(@pattern) AND LEFT(QualifiedName, @patternLength) = @pattern;";

    // Explicit: a public AddAsync(TenantId, StoredQueryRecord, ...) beside the template port's overload would make
    // AddAsync(tenant, null, ct) ambiguous for existing callers of this class.
    /// <inheritdoc />
    async Task<bool> IStoredQueryStore.AddAsync(TenantId tenantId, StoredQueryRecord query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await RunInWriteTransactionAsync(
            tenantId,
            async (transaction, ct) =>
            {
                await using SqlCommand command = CreateCommand(
                    transaction,
                    tenantId,
                    AddStoredQuerySql,
                    SqlParameters.NVarCharMax("@name", query.Name.Value),
                    SqlParameters.Int("@major", query.Version.Major),
                    SqlParameters.Int("@minor", query.Version.Minor),
                    SqlParameters.Int("@patch", query.Version.Patch),
                    SqlParameters.NVarCharMax("@queryType", query.QueryType),
                    SqlParameters.NVarCharMax("@q", query.Q),
                    SqlParameters.DateTime2Utc("@saved", query.Saved));
                return (bool)(await command.ExecuteScalarAsync(ct))!;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<StoredQueryRecord?> GetAsync(
        TenantId tenantId,
        QualifiedQueryName name,
        QueryVersionPattern version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        return await QueryFirstOrDefaultAsync(
            tenantId,
            SelectStoredQuerySql,
            ReadStoredQuery,
            cancellationToken,
            SqlParameters.NVarCharMax("@name", name.Value),
            NullableInt("@major", version.Major),
            NullableInt("@minor", version.Minor),
            NullableInt("@patch", version.Patch));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StoredQueryRecord>> ListAsync(
        TenantId tenantId,
        string? namePattern,
        CancellationToken cancellationToken)
    {
        List<StoredQueryRecord> queries;
        if (string.IsNullOrEmpty(namePattern))
        {
            queries = await QueryListAsync(tenantId, SelectStoredQueriesColumns + ";", ReadStoredQuery, cancellationToken);
        }
        else if (namePattern.Contains("::", StringComparison.Ordinal))
        {
            queries = await QueryListAsync(
                tenantId,
                SelectStoredQueriesByNameSql,
                ReadStoredQuery,
                cancellationToken,
                SqlParameters.NVarCharMax("@pattern", namePattern));
        }
        else
        {
            queries = await QueryListAsync(
                tenantId,
                SelectStoredQueriesByPrefixSql,
                ReadStoredQuery,
                cancellationToken,
                SqlParameters.NVarCharMax("@pattern", namePattern),
                SqlParameters.Int("@patternLength", namePattern.Length));
        }

        // Sorted here so the order is ordinal in UTF-16 code units, as the port requires, whatever the collation does.
        queries.Sort(static (left, right) =>
        {
            int byName = string.CompareOrdinal(left.Name.Value, right.Name.Value);
            return byName != 0 ? byName : left.Version.CompareTo(right.Version);
        });
        return queries;
    }

    private static SqlParameter NullableInt(string name, int? value) =>
        new(name, SqlDbType.Int) { Value = (object?)value ?? DBNull.Value };

    private static StoredQueryRecord ReadStoredQuery(SqlDataReader reader) =>
        new(
            QualifiedQueryName.Parse(reader.GetString(0)),
            new QueryVersion(reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3)),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetUtcDateTimeOffset(6));
}
