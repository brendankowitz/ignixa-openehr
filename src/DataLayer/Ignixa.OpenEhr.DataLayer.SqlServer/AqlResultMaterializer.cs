// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Data.SqlTypes;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>Reads a compiled query's result set into typed rows while enforcing the row and byte caps.</summary>
internal static class AqlResultMaterializer
{
    // JSON type codes reported by OPENJSON.
    private const int JsonString = 1;
    private const int JsonNumber = 2;
    private const int JsonBoolean = 3;

    /// <summary>
    /// Reads every row. The caps are enforced while reading, so an over-cap result is never fully buffered.
    /// </summary>
    /// <exception cref="AqlNotSupportedException">A value or the result exceeds what can be returned faithfully.</exception>
    public static async Task<List<IReadOnlyList<object?>>> ReadAsync(
        SqlDataReader reader,
        CompiledAqlQuery query,
        int rowCap,
        int byteCap,
        bool rowsAreCapped,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>();
        long bytes = 0;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rowsAreCapped && rows.Count >= rowCap)
            {
                throw new AqlNotSupportedException(
                    $"The result has more than {rowCap} rows, the configured limit. Add a LIMIT or a fetch no larger than {rowCap}, and page through the rest.");
            }

            var row = new object?[query.Projections.Count];
            int ordinal = 0;
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = ReadValue(reader, query.Projections[i], ref ordinal);
                bytes += Size(row[i]);
            }

            if (bytes > byteCap)
            {
                throw new AqlNotSupportedException(
                    $"The result is larger than {byteCap} bytes, the configured limit. Select fewer or smaller values, or page with LIMIT.");
            }

            rows.Add(row);
        }

        return rows;
    }

    private static object? ReadValue(SqlDataReader reader, AqlProjection projection, ref int ordinal)
    {
        switch (projection.Kind)
        {
            case AqlProjectionKind.Count:
                return reader.GetInt64(ordinal++);
            case AqlProjectionKind.MinMax:
                return ReadExtreme(reader, projection.Function, ref ordinal);
            default:
                string? text = reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
                int type = reader.IsDBNull(ordinal + 1) ? 0 : Convert.ToInt32(reader.GetValue(ordinal + 1), CultureInfo.InvariantCulture);
                ordinal += 2;
                return ToValue(text, type);
        }
    }

    private static object? ToValue(string? text, int type)
    {
        if (text is null || type == 0)
        {
            return null;
        }

        switch (type)
        {
            case JsonString:
                return text;
            case JsonNumber:
                return ParseNumber(text);
            case JsonBoolean:
                return text == "true";
            default:
                using (JsonDocument document = JsonDocument.Parse(text))
                {
                    return document.RootElement.Clone();
                }
        }
    }

    private static decimal ParseNumber(string text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value)
            ? Normalize(value)
            : throw new AqlNotSupportedException($"The stored number {text} is outside the range of a decimal and cannot be returned.");

    private static decimal Normalize(decimal value) => value / 1.0000000000000000000000000000m;

    private static object? ReadExtreme(SqlDataReader reader, string function, ref int ordinal)
    {
        SqlDecimal number = reader.GetSqlDecimal(ordinal);
        string? text = reader.IsDBNull(ordinal + 1) ? null : reader.GetString(ordinal + 1);
        long numbers = reader.GetInt64(ordinal + 2);
        long strings = reader.GetInt64(ordinal + 3);
        long others = reader.GetInt64(ordinal + 4);
        ordinal += 5;
        if (others > 0)
        {
            throw new AqlNotSupportedException(
                $"{function} is only defined over numbers or over strings; this path also has values of another type (objects, arrays or booleans).");
        }

        if (numbers > 0 && strings > 0)
        {
            throw new AqlNotSupportedException($"{function} is not defined over a path that has both numbers and strings.");
        }

        if (numbers > 0)
        {
            return Normalize(number.Value);
        }

        return strings > 0 ? text : null;
    }

    private static long Size(object? value) => value switch
    {
        null => 0,
        string text => 2L * text.Length,
        decimal => 16,
        long => 8,
        bool => 1,
        JsonElement json => 2L * json.GetRawText().Length,
        _ => 0,
    };
}
