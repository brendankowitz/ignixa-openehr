// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// A fact that needs SQL Server, as the SqlServer data layer's tests have it: skipped, not failed, when
/// <see cref="EnvironmentVariable"/> is not set. The variable names a server database such as <c>master</c>; the test
/// creates and drops its own database there.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class SqlServerFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION";

    public SqlServerFactAttribute()
    {
        if (ServerConnection is null)
        {
            Skip = $"SQL Server is not configured; set {EnvironmentVariable} to run.";
        }
    }

    /// <summary>Gets the configured server connection string, or null when SQL Server is not configured.</summary>
    public static string? ServerConnection =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;
}
