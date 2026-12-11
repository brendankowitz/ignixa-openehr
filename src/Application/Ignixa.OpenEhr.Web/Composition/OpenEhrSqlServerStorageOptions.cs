// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// The SQL Server storage settings, bound from <c>OpenEhr:Storage:SqlServer</c> by
/// <see cref="OpenEhrStorageOptionsSetup"/> only when the provider is SQL Server.
/// </summary>
/// <remarks>
/// The connection string is a secret: it is never logged, and this type does not print it (it is not a record, whose
/// generated <c>ToString</c> would).
/// </remarks>
/// <param name="connectionString">A well-formed SQL Server connection string; the setup has parsed it.</param>
/// <param name="aql">The AQL executor's limits, from <c>OpenEhr:Storage:SqlServer:Aql</c>.</param>
internal sealed class OpenEhrSqlServerStorageOptions(string connectionString, SqlServerAqlOptions aql)
{
    /// <summary>Gets the connection string of the database every tenant's data is stored in.</summary>
    public string ConnectionString { get; } = connectionString;

    /// <summary>Gets the limits the <see cref="SqlServerAqlExecutor"/> enforces.</summary>
    public SqlServerAqlOptions Aql { get; } = aql;

    /// <summary>
    /// Resolves <paramref name="tenantId"/>'s connection string for the SQL Server store and AQL executor. Every tenant
    /// shares the one configured database for now; per-tenant connection strings are future work.
    /// </summary>
    public string ConnectionStringFor(TenantId tenantId) => ConnectionString;
}
