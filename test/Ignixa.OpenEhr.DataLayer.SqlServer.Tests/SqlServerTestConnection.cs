// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Reads the SQL Server connection that integration tests run against. The connection points at a
/// server database such as <c>master</c>; the fixture creates and drops its own databases there.
/// </summary>
internal static class SqlServerTestConnection
{
    public const string EnvironmentVariable = "IGNIXA_OPENEHR_SQLSERVER_TEST_CONNECTION";

    public static string? Value
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable(EnvironmentVariable);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }

    public static string Required =>
        Value ?? throw new InvalidOperationException($"{EnvironmentVariable} is not set; SQL Server tests must be skipped.");
}
