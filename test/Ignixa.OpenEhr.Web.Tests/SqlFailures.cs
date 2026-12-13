// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.Web.Tests;

internal static class SqlFailures
{
    /// <summary>The server every error of <see cref="Create"/> names.</summary>
    public const string Server = "zq7secret-sql.database.windows.net";

    // SqlClient has no public way to make a SqlException; this builds one through its internal factory, as the provider
    // does, with one error per number, each carrying the message.
    public static SqlException Create(string message, params int[] numbers)
    {
        const BindingFlags Internal = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        MethodInfo add = typeof(SqlErrorCollection).GetMethod("Add", Internal)!;
        ConstructorInfo newError = typeof(SqlError).GetConstructor(
            Internal,
            [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int), typeof(Exception)])!;
        foreach (int number in numbers)
        {
            add.Invoke(errors, [newError.Invoke([number, (byte)0, (byte)20, Server, message, string.Empty, 0, null])]);
        }

        MethodInfo create = typeof(SqlException).GetMethod("CreateException", Internal, [typeof(SqlErrorCollection), typeof(string)])!;

        return (SqlException)create.Invoke(null, [errors, "16.00.0000"])!;
    }
}
