// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// An AQL result set. Cells stay <see cref="JsonElement"/>s because a column can hold a primitive, a canonical RM object
/// or null; read RM objects with <c>OpenEhrJson.Deserialize</c>. The elements are detached from any document.
/// </summary>
public sealed class OpenEhrResultSet
{
    private OpenEhrResultSet(JsonElement obj)
    {
        Meta = obj.TryGetProperty("meta", out JsonElement meta) && meta.ValueKind != JsonValueKind.Null ? RestJson.Object(meta, "meta").Clone() : null;
        Name = RestJson.OptionalString(obj, "name");
        Query = RestJson.OptionalString(obj, "q");
        Columns = obj.TryGetProperty("columns", out JsonElement columns) && columns.ValueKind != JsonValueKind.Null
            ? [.. RestJson.Array(columns, "columns").EnumerateArray().Select(Column)]
            : [];
        Rows = obj.TryGetProperty("rows", out JsonElement rows)
            ? [.. RestJson.Array(rows, "rows").EnumerateArray().Select(Row)]
            : throw new JsonException("Required property 'rows' is missing.");
    }

    /// <summary>The server's <c>meta</c> object (href, schema version, executed AQL and so on), if sent.</summary>
    public JsonElement? Meta { get; }

    public string? Name { get; }

    /// <summary>The AQL the server executed (<c>q</c>).</summary>
    public string? Query { get; }

    public IReadOnlyList<OpenEhrResultColumn> Columns { get; }

    public IReadOnlyList<IReadOnlyList<JsonElement>> Rows { get; }

    internal static OpenEhrResultSet Parse(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);

        // Meta and cells are exposed as raw elements, so every string in them is decoded once here; a caller reading one
        // later can then never hit the reader's InvalidOperationException for invalid Unicode.
        RestJson.RequireValidStrings(document.RootElement);
        return new OpenEhrResultSet(RestJson.Object(document.RootElement, "the result set"));
    }

    private static OpenEhrResultColumn Column(JsonElement element)
    {
        JsonElement obj = RestJson.Object(element, "a column");
        return new OpenEhrResultColumn(RestJson.RequiredString(obj, "name"), RestJson.OptionalString(obj, "path"));
    }

    private static IReadOnlyList<JsonElement> Row(JsonElement element)
        => [.. RestJson.Array(element, "a row").EnumerateArray().Select(cell => cell.Clone())];
}
