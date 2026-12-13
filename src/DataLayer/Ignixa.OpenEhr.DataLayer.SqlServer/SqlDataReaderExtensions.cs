// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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
}
