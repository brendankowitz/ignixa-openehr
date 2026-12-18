// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// A fact that loads a large dataset into SQL Server. It is skipped, not failed, unless SQL Server is configured
/// (<see cref="SqlServerTestConnection.EnvironmentVariable"/>) and <see cref="EnvironmentVariable"/> is set to
/// <c>1</c> or <c>true</c>, so no standard or integration run ever starts a load by accident.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class SqlServerBenchmarkFactAttribute : FactAttribute
{
    /// <summary>The environment variable that opts in to benchmarks.</summary>
    public const string EnvironmentVariable = "IGNIXA_OPENEHR_SQLSERVER_BENCHMARK";

    public SqlServerBenchmarkFactAttribute()
    {
        if (SqlServerTestConnection.Value is null)
        {
            Skip = $"SQL Server is not configured; set {SqlServerTestConnection.EnvironmentVariable} to run.";
        }
        else if (!IsEnabled(Environment.GetEnvironmentVariable(EnvironmentVariable)))
        {
            Skip = $"Benchmarks are opt-in; set {EnvironmentVariable}=1 to run.";
        }
    }

    private static bool IsEnabled(string? value) =>
        value is not null && (value.Trim() == "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
}
