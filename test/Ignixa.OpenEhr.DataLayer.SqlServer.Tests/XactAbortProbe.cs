// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Makes a statement fail unless the session that runs it has <c>XACT_ABORT ON</c>, by adding a CHECK constraint to a
/// table in a test's own database. A trigger cannot observe this: triggers run with <c>XACT_ABORT</c> on whatever the
/// session says, so a trigger would report on even when the session is off. A scalar function called from a
/// constraint runs in the caller's session options, so <c>@@OPTIONS</c> there is the session's own setting.
/// </summary>
internal static class XactAbortProbe
{
    private const string FunctionSql =
        """
        CREATE FUNCTION dbo.IsXactAbortOn() RETURNS int
        AS BEGIN RETURN CASE WHEN (@@OPTIONS & 16384) = 16384 THEN 1 ELSE 0 END; END;
        """;

    /// <summary>Creates the function the constraints call; run once per database before <see cref="RequireOnAsync"/>.</summary>
    public static Task InstallAsync(string database) => TestSql.ExecuteAsync(database, FunctionSql);

    /// <summary>Makes every insert into <paramref name="table"/> (constant, schema-qualified) fail unless the session has <c>XACT_ABORT ON</c>.</summary>
    public static Task RequireOnAsync(string database, string table) =>
        TestSql.ExecuteAsync(
            database,
            $"ALTER TABLE {table} ADD CONSTRAINT CK_XactAbortIsOn CHECK (dbo.IsXactAbortOn() = 1);");
}
