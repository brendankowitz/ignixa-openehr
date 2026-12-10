// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>The SQL Server contract suites, which share one <see cref="SqlServerContractDatabase"/>.</summary>
[CollectionDefinition(Name)]
public sealed class SqlServerContractSuites : ICollectionFixture<SqlServerContractDatabase>
{
    public const string Name = "SQL Server contract suites";
}
