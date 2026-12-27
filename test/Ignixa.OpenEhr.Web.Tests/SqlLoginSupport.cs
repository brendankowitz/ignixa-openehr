// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// What a test needs to run as a restricted SQL login, as the SqlServer data layer's tests have it. The tests create a server
/// login, so the administrative test connection must belong to a principal holding <c>ALTER ANY LOGIN</c> (for example
/// <c>sa</c>) on a server in mixed mode. Discovery does no I/O: the tests are enabled for a SQL-authentication test
/// connection, and for an Integrated or Entra one only when <see cref="OptInVariable"/> is set. xUnit v2 cannot skip at run
/// time, so <see cref="RequirePrerequisitesAsync"/> makes an enabled test fail, with the reason, on a server that cannot create
/// SQL logins; it is never a silent pass.
/// </summary>
/// <remarks>
/// This is a copy of the SqlServer data layer tests' <c>SqlLoginSupport</c>, kept on purpose: sharing it through
/// <c>Ignixa.OpenEhr.DataLayer.TestSupport</c> would add a <c>Microsoft.Data.SqlClient</c> dependency to that project (the
/// Web tests already reach the assemblies transitively, so the cost is that new dependency, not a new reference to
/// them) for about eighty lines. Keep the two copies in step.
/// </remarks>
internal static class SqlLoginSupport
{
    /// <summary>Set to <c>1</c> to run the login tests on an Integrated or Entra test connection that can create logins.</summary>
    public const string OptInVariable = "IGNIXA_OPENEHR_SQLSERVER_TEST_LOGINS";

    /// <summary>Gets why the login tests are not enabled for this configuration, or null when they are. Reads configuration only.</summary>
    public static string? DisabledReason()
    {
        if (SqlServerFactAttribute.ServerConnection is not { } server)
        {
            return $"SQL Server is not configured; set {SqlServerFactAttribute.EnvironmentVariable} to run.";
        }

        var builder = new SqlConnectionStringBuilder(server);
        bool sqlAuthentication = !builder.IntegratedSecurity
            && builder.Authentication == SqlAuthenticationMethod.NotSpecified
            && !string.IsNullOrEmpty(builder.UserID);
        return sqlAuthentication || Environment.GetEnvironmentVariable(OptInVariable) == "1"
            ? null
            : $"The test connection is not SQL authentication; set {OptInVariable}=1 to run the login tests with an administrator that has ALTER ANY LOGIN on a mixed-mode server.";
    }

    /// <summary>Fails, with the reason, unless the server allows SQL logins and the administrative connection can create them.</summary>
    public static async Task RequirePrerequisitesAsync(string server)
    {
        await using var connection = new SqlConnection(server);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT CAST(SERVERPROPERTY('IsIntegratedSecurityOnly') AS int), CAST(HAS_PERMS_BY_NAME(NULL, NULL, 'ALTER ANY LOGIN') AS int);",
            connection);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        if (await reader.IsDBNullAsync(0) || reader.GetInt32(0) == 1)
        {
            throw new InvalidOperationException("The login tests need a server that allows SQL authentication (mixed mode); this server is Windows-authentication only.");
        }

        if (await reader.IsDBNullAsync(1) || reader.GetInt32(1) != 1)
        {
            throw new InvalidOperationException("The login tests need an administrative test connection with ALTER ANY LOGIN (for example sa) to create the login.");
        }
    }

    /// <summary>
    /// A connection string for <paramref name="login"/> on the database <paramref name="databaseConnection"/> names, built as
    /// SQL authentication explicitly: whatever the administrative connection used (Windows, Entra ID, an access token) is
    /// cleared so that the restricted login is the identity the server sees. Pooling is off so the session is not retained
    /// for reuse, but SQL Server may still be ending it when the client close returns.
    /// </summary>
    public static string ConnectionFor(string databaseConnection, string login, string password) =>
        new SqlConnectionStringBuilder(databaseConnection)
        {
            IntegratedSecurity = false,
            Authentication = SqlAuthenticationMethod.NotSpecified,
            UserID = login,
            Password = password,
            Pooling = false,
        }.ConnectionString;

    /// <summary>Drops the test login, allowing up to five seconds for SQL Server to finish ending its sessions.</summary>
    public static async Task DropLoginAsync(string server, string login)
    {
        await using var connection = new SqlConnection(server);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            """
            DECLARE @sql nvarchar(max) = N'DROP LOGIN ' + QUOTENAME(@login);
            DECLARE @until datetime2 = DATEADD(second, 5, SYSUTCDATETIME());
            WHILE EXISTS (SELECT 1 FROM sys.server_principals WHERE name = @login)
            BEGIN
                BEGIN TRY
                    EXEC sys.sp_executesql @sql;
                    BREAK;
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() <> 15434 OR SYSUTCDATETIME() >= @until
                        THROW;
                    WAITFOR DELAY '00:00:00.100';
                END CATCH;
            END;
            """,
            connection);
        command.CommandTimeout = 10;
        command.Parameters.Add("@login", SqlDbType.NVarChar, 128).Value = login;
        await command.ExecuteNonQueryAsync();
    }
}
