// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers.Binary;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Reads storage column values back into the domain's types.</summary>
internal static class SqlDataReaderExtensions
{
    /// <summary>Reads a <c>datetime2</c> column, which the store always writes as UTC, as an instant with offset zero.</summary>
    public static DateTimeOffset GetUtcDateTimeOffset(this SqlDataReader reader, int ordinal) =>
        new(DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc));

    /// <summary>Reads a nullable text column.</summary>
    public static string? GetNullableString(this SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>
    /// Reads text selected as <c>CAST(column AS varbinary(max))</c>, the counterpart of <see cref="SqlParameters.Utf16CodeUnits"/>.
    /// </summary>
    public static string GetUtf16CodeUnits(this SqlDataReader reader, int ordinal)
    {
        byte[] units = reader.GetSqlBinary(ordinal).Value;
        return string.Create(units.Length / sizeof(char), units, static (text, units) =>
        {
            for (int i = 0; i < text.Length; i++)
            {
                text[i] = (char)BinaryPrimitives.ReadUInt16LittleEndian(units.AsSpan(i * sizeof(char)));
            }
        });
    }
}
