// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Buffers;
using System.Data.SqlTypes;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer;

/// <summary>
/// Reads a compiled query's result set into typed rows while enforcing the row and byte caps.
/// </summary>
/// <remarks>
/// The reader must be opened with <see cref="System.Data.CommandBehavior.SequentialAccess"/>: text columns are then
/// streamed in bounded chunks and never buffered whole, and every row's columns are read once, in order. A text
/// value is read only as far as the remaining byte budget allows, so a value far above the cap costs at most the
/// cap, never its own size. Strings are charged at two bytes per char. A whole object is kept as its UTF-8 text and
/// charged that size plus <see cref="AqlJsonObjectBuffer.ObjectOverhead"/>. Any other JSON object or array is charged at
/// <see cref="JsonBytesPerChar"/> bytes per char of its text before it is parsed: each token is at least one char
/// and a parsed document spends 12 bytes of database row on it, plus the copy of the text.
/// </remarks>
internal static class AqlResultMaterializer
{
    /// <summary>Bytes charged per char of JSON text, which bounds what its parsed form retains.</summary>
    internal const int JsonBytesPerChar = 16;

    private const int ChunkChars = 4096;

    // The decimal places of the exact number domain, and so of a SUM or AVG result.
    private const int TotalScale = 18;

    // Match canonical storage's nesting limit without relaxing the result byte budget.
    private static readonly JsonDocumentOptions StoredJsonOptions = new() { MaxDepth = 256 };

    // The type code of a whole object, constant in the compiled query.
    private const int CanonicalObject = 5;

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
        var budget = new AqlResultBudget(byteCap);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (rowsAreCapped && rows.Count >= rowCap)
            {
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Unspecified,
                    $"The result has more than {rowCap} rows, the configured limit. Add a LIMIT or a fetch no larger than {rowCap}, and page through the rest.")
                {
                    IsResultLimit = true,
                };
            }

            var row = new object?[query.Projections.Count];
            int ordinal = 0;
            for (int i = 0; i < row.Length; i++)
            {
                (object? value, int next) = await ReadValueAsync(reader, query.Projections[i], ordinal, budget, cancellationToken)
                    .ConfigureAwait(false);
                if (value is null)
                {
                    budget.Charge(4);
                }

                row[i] = value;
                ordinal = next;
            }

            rows.Add(row);
        }

        return rows;
    }

    private static async Task<(object? Value, int Next)> ReadValueAsync(
        SqlDataReader reader, AqlProjection projection, int ordinal, AqlResultBudget budget, CancellationToken cancellationToken)
    {
        switch (projection.Kind)
        {
            case AqlProjectionKind.Count:
                budget.Charge(8);
                return (reader.GetInt64(ordinal), ordinal + 1);
            case AqlProjectionKind.MinMax:
                return (await ReadExtremeAsync(reader, projection.Function, ordinal, budget, cancellationToken).ConfigureAwait(false), ordinal + 7);
            case AqlProjectionKind.Sum or AqlProjectionKind.Average:
                return (ReadTotal(reader, projection, ordinal, budget), ordinal + 4);
            case AqlProjectionKind.Literal:
                return (await ReadLiteralAsync(reader, ordinal, budget, cancellationToken).ConfigureAwait(false), ordinal + 1);
            case AqlProjectionKind.CanonicalObject:
                using (AqlJsonObjectBuffer? json = await ReadObjectTextAsync(reader, ordinal, budget, cancellationToken).ConfigureAwait(false))
                {
                    int code = await ReadTypeAsync(reader, ordinal + 1, cancellationToken).ConfigureAwait(false);
                    return (ToCanonicalObject(json, code, budget), ordinal + 2);
                }

            default:
                string? text = await ReadTextAsync(reader, ordinal, budget, cancellationToken).ConfigureAwait(false);
                int type = await ReadTypeAsync(reader, ordinal + 1, cancellationToken).ConfigureAwait(false);
                return (ToValue(text, type, budget), ordinal + 2);
        }
    }

    private static async Task<int> ReadTypeAsync(SqlDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false)
            ? 0
            : Convert.ToInt32(reader.GetValue(ordinal), CultureInfo.InvariantCulture);

    private static async Task<AqlJsonObjectBuffer?> ReadObjectTextAsync(
        SqlDataReader reader, int ordinal, AqlResultBudget budget, CancellationToken cancellationToken)
    {
        if (await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        // Disposed before the type code is read: sequential access allows one open column at a time.
        using TextReader source = reader.GetTextReader(ordinal);
        return await AqlJsonObjectBuffer.ReadAsync(source, budget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads a text column in chunks, stopping with a not-supported result as soon as it holds more chars than the
    /// remaining budget can pay for at two bytes each. The returned text is not yet charged.
    /// </summary>
    private static async Task<string?> ReadTextAsync(SqlDataReader reader, int ordinal, AqlResultBudget budget, CancellationToken cancellationToken)
    {
        if (await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        long maxChars = budget.Remaining / 2;
        char[] chunk = ArrayPool<char>.Shared.Rent((int)Math.Min(ChunkChars, maxChars + 1));
        try
        {
            using TextReader source = reader.GetTextReader(ordinal);
            var text = new StringBuilder();
            int read;
            while ((read = await source.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (text.Length + (long)read > maxChars)
                {
                    throw budget.Exceeded();
                }

                text.Append(chunk, 0, read);
            }

            return text.ToString();
        }
        finally
        {
            ArrayPool<char>.Shared.Return(chunk);
        }
    }

    /// <summary>
    /// Reads a SELECT literal, typed by the parameter the compiler bound it as; the returned value is charged like
    /// a stored value of the same type.
    /// </summary>
    private static async Task<object?> ReadLiteralAsync(SqlDataReader reader, int ordinal, AqlResultBudget budget, CancellationToken cancellationToken)
    {
        Type type = reader.GetFieldType(ordinal);
        if (type == typeof(string))
        {
            string? text = await ReadTextAsync(reader, ordinal, budget, cancellationToken).ConfigureAwait(false);
            budget.Charge(2L * (text?.Length ?? 0));
            return text;
        }

        if (await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidDataException($"The database returned null for a literal of type {type.Name}.");
        }

        if (type == typeof(long))
        {
            budget.Charge(8);
            return reader.GetInt64(ordinal);
        }

        if (type == typeof(decimal))
        {
            budget.Charge(16);
            return ParseNumber(reader.GetSqlDecimal(ordinal).ToString());
        }

        if (type == typeof(bool))
        {
            budget.Charge(1);
            return reader.GetBoolean(ordinal);
        }

        throw new InvalidDataException($"The database returned a literal of the unexpected type {type.Name}.");
    }

    /// <summary>
    /// The whole object of a cell: null for type code 0, its charged text for 5. Anything else is corrupt stored data,
    /// which is a fault and never a missing value.
    /// </summary>
    internal static AqlJsonObject? ToCanonicalObject(AqlJsonObjectBuffer? text, int type, AqlResultBudget budget) => (type, text) switch
    {
        (0, _) => null,
        (CanonicalObject, not null) => text.ToObject(budget),
        _ => throw new InvalidDataException("The database returned a whole object without its text or with an unexpected type code."),
    };

    private static object? ToValue(string? text, int type, AqlResultBudget budget)
    {
        if (text is null || type == 0)
        {
            return null;
        }

        switch (type)
        {
            case JsonString:
                budget.Charge(2L * text.Length);
                return text;
            case JsonNumber:
                budget.Charge(16);
                return ParseNumber(text);
            case JsonBoolean:
                budget.Charge(1);
                return text == "true";
            default:
                // Charged before parsing, so an object or array that cannot be afforded is never materialized.
                budget.Charge((long)JsonBytesPerChar * text.Length);
                using (JsonDocument document = JsonDocument.Parse(text, StoredJsonOptions))
                {
                    return document.RootElement.Clone();
                }
        }
    }

    private static decimal ParseNumber(string text) =>
        AqlExactNumber.TryParse(text, out decimal value)
            ? Normalize(value)
            : throw new AqlNotSupportedException(AqlUnsupportedReason.StoredValue, "A stored number cannot be returned exactly within the supported decimal range and precision.");

    private static decimal Normalize(decimal value) => value / 1.0000000000000000000000000000m;

    /// <summary>Reverses the text key: SOH SOH is NUL, SOH STX is SOH, and the terminal NUL ends the key.</summary>
    private static string DecodeKey(string key, int start)
    {
        if (key.Length <= start || key[^1] != '\0')
        {
            throw new InvalidDataException("The database returned a text key without its terminator.");
        }

        var text = new StringBuilder(key.Length - start);
        for (int i = start; i < key.Length - 1; i++)
        {
            char c = key[i];
            if (c != '\u0001')
            {
                text.Append(c);
                continue;
            }

            i++;
            text.Append(key[i] == '\u0001' ? '\0' : '\u0001');
        }

        return text.ToString();
    }

    private static async Task<object?> ReadExtremeAsync(
        SqlDataReader reader, string function, int ordinal, AqlResultBudget budget, CancellationToken cancellationToken)
    {
        SqlDecimal number = reader.GetSqlDecimal(ordinal);

        // A key is charged as read, at its encoded size, which is never below what its text will retain.
        string? textKey = await ReadTextAsync(reader, ordinal + 1, budget, cancellationToken).ConfigureAwait(false);
        budget.Charge(2L * (textKey?.Length ?? 0));
        string? instantKey = await ReadTextAsync(reader, ordinal + 2, budget, cancellationToken).ConfigureAwait(false);
        budget.Charge(2L * (instantKey?.Length ?? 0));
        long numbers = reader.GetInt64(ordinal + 3);
        long strings = reader.GetInt64(ordinal + 4);
        long instants = reader.GetInt64(ordinal + 5);
        long others = reader.GetInt64(ordinal + 6);
        if (others > 0)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Aggregate,
                $"{function} is only defined over numbers, over strings or over date-times; this path also has values of another type (objects, arrays or booleans).");
        }

        if ((numbers > 0 ? 1 : 0) + (strings > 0 ? 1 : 0) + (instants > 0 ? 1 : 0) > 1)
        {
            throw new AqlNotSupportedException(AqlUnsupportedReason.Aggregate, $"{function} is not defined over a path that mixes numbers, strings and date-times.");
        }

        if (numbers > 0)
        {
            budget.Charge(16);
            return ParseNumber(number.ToString());
        }

        if (strings > 0)
        {
            return DecodeKey(textKey!, 0);
        }

        return instants > 0 ? DecodeKey(instantKey!, AqlSqlCompiler.InstantKeyPrefixLength) : null;
    }

    /// <summary>
    /// Reads SUM or AVG from the integer-part sum, the fraction sum and the counts of numbers and other values (see
    /// <see cref="AqlProjectionKind.Sum"/>). The total is exact in units of 1e-18; AVG is returned only when the
    /// count divides it, so the mean never needs rounding, and either result only when it is an exact decimal.
    /// </summary>
    private static decimal? ReadTotal(SqlDataReader reader, AqlProjection projection, int ordinal, AqlResultBudget budget)
    {
        SqlDecimal integers = reader.GetSqlDecimal(ordinal);
        SqlDecimal fractions = reader.GetSqlDecimal(ordinal + 1);
        long numbers = reader.GetInt64(ordinal + 2);
        long others = reader.GetInt64(ordinal + 3);
        if (others > 0)
        {
            throw new AqlNotSupportedException(
                AqlUnsupportedReason.Aggregate,
                $"{projection.Function} is only defined over numbers; this path also has values of another type (strings, date-times, booleans, objects or arrays).");
        }

        if (numbers == 0)
        {
            return null;
        }

        BigInteger total = Units(integers) + Units(fractions);
        if (projection.Kind == AqlProjectionKind.Average)
        {
            total = BigInteger.DivRem(total, numbers, out BigInteger remainder);
            if (!remainder.IsZero)
            {
                throw new AqlNotSupportedException(
                    AqlUnsupportedReason.Calculation,
                    $"{projection.Function} of these values is not supported: the exact mean has more than {TotalScale} decimal places, and it is never rounded.");
            }
        }

        budget.Charge(16);
        string magnitude = BigInteger.Abs(total).ToString(CultureInfo.InvariantCulture).PadLeft(TotalScale + 1, '0');
        string text = (total.Sign < 0 ? "-" : string.Empty) + magnitude[..^TotalScale] + "." + magnitude[^TotalScale..];
        return AqlExactNumber.TryParse(text, out decimal value)
            ? Normalize(value)
            : throw new AqlNotSupportedException(
                AqlUnsupportedReason.Calculation,
                $"{projection.Function} of these values cannot be returned exactly: the result needs more than 28 significant digits.");
    }

    /// <summary>The exact value of a SQL decimal of scale at most <see cref="TotalScale"/>, in units of 1e-18.</summary>
    private static BigInteger Units(SqlDecimal value)
    {
        if (value.IsNull || value.Scale > TotalScale)
        {
            throw new InvalidDataException("The database returned a sum that is null or finer than 1e-18 beside a count of numbers.");
        }

        int[] data = value.Data;
        BigInteger magnitude = BigInteger.Zero;
        for (int i = data.Length - 1; i >= 0; i--)
        {
            magnitude = (magnitude << 32) + (uint)data[i];
        }

        magnitude *= BigInteger.Pow(10, TotalScale - value.Scale);
        return value.IsPositive ? magnitude : -magnitude;
    }
}
