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
/// <param name="applySchemaOnStartup">Whether the host deploys the schema before it starts.</param>
/// <param name="aql">The AQL executor's limits, from <c>OpenEhr:Storage:SqlServer:Aql</c>.</param>
/// <param name="lease">The hosted template authority timing, from <c>OpenEhr:Storage:SqlServer:Lease</c>.</param>
internal sealed class OpenEhrSqlServerStorageOptions(
    string connectionString, bool applySchemaOnStartup, SqlServerAqlOptions aql, SqlTemplateLeaseOptions lease)
{
    /// <summary>Gets the connection string of the database every tenant's data is stored in.</summary>
    public string ConnectionString { get; } = connectionString;

    /// <summary>
    /// Gets a value indicating whether the host applies the pending schema migrations (<see cref="SchemaDeployer"/>) once,
    /// before it starts serving; <see langword="false"/> by default.
    /// </summary>
    public bool ApplySchemaOnStartup { get; } = applySchemaOnStartup;

    /// <summary>Gets the limits the <see cref="SqlServerAqlExecutor"/> enforces.</summary>
    public SqlServerAqlOptions Aql { get; } = aql;

    /// <summary>Gets the timing used by the hosted SQL template authority.</summary>
    public SqlTemplateLeaseOptions Lease { get; } = lease;

    /// <summary>
    /// Resolves <paramref name="tenantId"/>'s connection string for the SQL Server store and AQL executor. Every tenant
    /// shares the one configured database for now; per-tenant connection strings are future work.
    /// </summary>
    public string ConnectionStringFor(TenantId tenantId) => ConnectionString;
}
