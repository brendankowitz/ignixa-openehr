// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A theory that needs SQL Server. It is skipped, not failed, when
/// <see cref="SqlServerTestConnection.EnvironmentVariable"/> is not configured.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (SqlServerTestConnection.Value is null)
        {
            Skip = $"SQL Server is not configured; set {SqlServerTestConnection.EnvironmentVariable} to run.";
        }
    }
}
