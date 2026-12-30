// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers.Binary;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Typed parameters matching the storage column types, so SQL Server never infers a type from a value: text is
/// <c>nvarchar(max)</c> (the key strings are unbounded and hashed as written) and instants are UTC <c>datetime2(7)</c>.
/// </summary>
internal static class SqlParameters
{
    /// <summary>An <c>nvarchar(max)</c> parameter; null is bound as SQL NULL.</summary>
    public static SqlParameter NVarCharMax(string name, string? value) =>
        new(name, SqlDbType.NVarChar, -1) { Value = (object?)value ?? DBNull.Value };

    /// <summary>
    /// A <c>varbinary(max)</c> parameter holding the UTF-16LE code units of <paramref name="value"/>; null is bound as SQL
    /// NULL. SQL casts it to <c>nvarchar(max)</c> to get the exact text: a text parameter turns an unpaired surrogate into
    /// U+FFFD. Its hash is that of the text.
    /// </summary>
    public static SqlParameter Utf16CodeUnits(string name, string? value)
    {
        byte[]? units = value is null ? null : new byte[value.Length * sizeof(char)];
        for (int i = 0; i < value?.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(units.AsSpan(i * sizeof(char)), value[i]);
        }

        return new(name, SqlDbType.VarBinary, -1) { Value = (object?)units ?? DBNull.Value };
    }

    /// <summary>
    /// A <c>datetime2(7)</c> parameter holding the UTC instant of <paramref name="value"/>. The tick precision equals
    /// <see cref="DateTimeOffset"/>'s, so the instant round-trips exactly; the original offset is not kept.
    /// </summary>
    public static SqlParameter DateTime2Utc(string name, DateTimeOffset value) =>
        new(name, SqlDbType.DateTime2) { Scale = 7, Value = value.UtcDateTime };

    /// <summary>A <c>uniqueidentifier</c> parameter; null is bound as SQL NULL.</summary>
    public static SqlParameter UniqueIdentifier(string name, Guid? value) =>
        new(name, SqlDbType.UniqueIdentifier) { Value = (object?)value ?? DBNull.Value };

    /// <summary>An <c>int</c> parameter.</summary>
    public static SqlParameter Int(string name, int value) =>
        new(name, SqlDbType.Int) { Value = value };

    /// <summary>A <c>bigint</c> parameter.</summary>
    public static SqlParameter BigInt(string name, long value) =>
        new(name, SqlDbType.BigInt) { Value = value };

    /// <summary>A <c>tinyint</c> parameter.</summary>
    public static SqlParameter TinyInt(string name, byte value) =>
        new(name, SqlDbType.TinyInt) { Value = value };

    /// <summary>A <c>bit</c> parameter.</summary>
    public static SqlParameter Bit(string name, bool value) =>
        new(name, SqlDbType.Bit) { Value = value };

    /// <summary>An <c>nvarchar(64)</c> parameter holding the id of a purge key.</summary>
    public static SqlParameter PurgeKeyId(string name, string value) =>
        new(name, SqlDbType.NVarChar, 64) { Value = value };

    /// <summary>A <c>binary(32)</c> parameter holding a SHA-256 value.</summary>
    public static SqlParameter Sha256(string name, byte[] value) =>
        new(name, SqlDbType.Binary, 32) { Value = value };
}
