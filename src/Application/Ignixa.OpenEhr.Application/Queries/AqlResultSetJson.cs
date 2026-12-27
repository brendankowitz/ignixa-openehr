// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using System.Text.Json;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Writes an <see cref="AqlResultSet"/> as an ITS-REST RESULT_SET:
/// <c>{"meta":{"_type":"RESULT_SET","_created":...,"_generator":...,"fetch":...,"offset":...,"resultsize":...},"name":...,"q":...,"columns":[{"name":...,"path":...}],"rows":[[...]]}</c>.
/// <c>_created</c> is UTC with milliseconds (<c>2026-12-11T01:02:03.004Z</c>); <c>fetch</c> and <c>offset</c> are
/// omitted when the request gave none, and a column's <c>path</c> when it has none (an aggregate);
/// <c>resultsize</c> is the number of rows written. <c>q</c> is the query as submitted (for a stored query, as stored),
/// and the top-level <c>name</c>, next to <c>q</c> as the ITS-REST Query API places it, is written only for a stored
/// query: its qualified name. The optional meta
/// <c>_executed_aql</c> (the query after parameter replacement) is deliberately not written: the submitted text is not
/// it (it still holds the placeholders and lacks the implicit <c>ehr_id</c> restriction), and parameter values are never
/// expanded into the response. The meta <c>_href</c> and <c>_schema_version</c> are not written either: they belong to
/// the Api, which knows the request URL. String escaping follows the writer's options, except in an
/// <see cref="AqlJsonObject"/> cell, which is written as its own text.
/// </summary>
public static class AqlResultSetJson
{
    private const string Generator = "Ignixa openEHR";

    /// <summary>Writes <paramref name="resultSet"/> as one JSON object.</summary>
    /// <exception cref="InvalidOperationException">
    /// A cell is not one of the values an executor returns (null, <see cref="string"/>, <see cref="bool"/>,
    /// <see cref="int"/>, <see cref="long"/>, <see cref="decimal"/>, a finite <see cref="double"/>, a
    /// <see cref="JsonElement"/> or an <see cref="AqlJsonObject"/>). The message names the cell's CLR type, never its value.
    /// The writer then holds a partial document, which the caller must discard.
    /// </exception>
    public static void Write(Utf8JsonWriter writer, AqlResultSet resultSet)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(resultSet);
        writer.WriteStartObject();
        WriteMeta(writer, resultSet);
        if (resultSet.Name is { } name)
        {
            writer.WriteString("name", name);
        }

        writer.WriteString("q", resultSet.Q);
        writer.WriteStartArray("columns");
        foreach (AqlResultColumn column in resultSet.Columns)
        {
            WriteColumn(writer, column);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("rows");
        foreach (IReadOnlyList<object?> row in resultSet.Rows)
        {
            writer.WriteStartArray();
            foreach (object? cell in row)
            {
                WriteCell(writer, cell);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteMeta(Utf8JsonWriter writer, AqlResultSet resultSet)
    {
        writer.WriteStartObject("meta");
        writer.WriteString("_type", "RESULT_SET");
        writer.WriteString(
            "_created",
            resultSet.Created.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        writer.WriteString("_generator", Generator);
        if (resultSet.Fetch is { } fetch)
        {
            writer.WriteNumber("fetch", fetch);
        }

        if (resultSet.Offset is { } offset)
        {
            writer.WriteNumber("offset", offset);
        }

        writer.WriteNumber("resultsize", resultSet.Rows.Count);
        writer.WriteEndObject();
    }

    private static void WriteColumn(Utf8JsonWriter writer, AqlResultColumn column)
    {
        writer.WriteStartObject();
        writer.WriteString("name", column.Name);
        if (column.Path is { } path)
        {
            writer.WriteString("path", path);
        }

        writer.WriteEndObject();
    }

    private static void WriteCell(Utf8JsonWriter writer, object? cell)
    {
        switch (cell)
        {
            case null:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            case double number when double.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case double:
                throw new InvalidOperationException("An AQL result cell is a non-finite double, which JSON cannot represent.");
            case JsonElement element:
                element.WriteTo(writer);
                break;
            case AqlJsonObject json:
                json.WriteTo(writer);
                break;
            default:
                throw new InvalidOperationException(
                    $"An AQL result cell of type {cell.GetType().FullName} cannot be written as JSON.");
        }
    }
}
