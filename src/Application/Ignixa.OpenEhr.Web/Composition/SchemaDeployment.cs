// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.SqlServer;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Applies the embedded schema migrations to the SQL Server database <paramref name="connectionString"/> names. The host
/// uses <see cref="SchemaDeployer.DeployAsync(string, CancellationToken)"/>; it is a delegate because deploying is I/O
/// against a database the composition tests do not have.
/// </summary>
internal delegate Task SchemaDeployment(string connectionString, CancellationToken cancellationToken);
