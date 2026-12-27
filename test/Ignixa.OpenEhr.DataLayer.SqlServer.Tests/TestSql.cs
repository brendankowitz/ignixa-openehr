// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Parameterized ad hoc SQL for asserting on deployed schema.</summary>
internal static class TestSql
{
    public static async Task ExecuteAsync(string connectionString, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using SqlCommand command = Create(connection, sql, parameters);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task<IReadOnlyList<T>> QueryAsync<T>(
        string connectionString,
        string sql,
        Func<SqlDataReader, T> map,
        params (string Name, object? Value)[] parameters)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using SqlCommand command = Create(connection, sql, parameters);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        List<T> rows = [];
        while (await reader.ReadAsync())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using SqlCommand command = Create(connection, sql, parameters);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public static Task<IReadOnlyList<string>> StringsAsync(string connectionString, string sql, params (string Name, object? Value)[] parameters) =>
        QueryAsync(connectionString, sql, reader => reader.GetString(0), parameters);

    /// <summary>The UTF-16LE code units of <paramref name="text"/>, unpaired surrogates included, to bind text SQL Server must keep exactly.</summary>
    public static byte[] CodeUnits(string text) => [.. text.SelectMany(unit => new[] { (byte)unit, (byte)(unit >> 8) })];

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Test-only helper; every caller passes constant SQL and binds values as parameters.")]
    private static SqlCommand Create(SqlConnection connection, string sql, (string Name, object? Value)[] parameters)
    {
        var command = new SqlCommand(sql, connection);
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
