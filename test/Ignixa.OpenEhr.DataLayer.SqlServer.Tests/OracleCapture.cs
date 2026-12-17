// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// One recorded EHRbase AQL response from <c>vendor/ehrbase-oracle/captures/aql/results</c>, still in the corpus's
/// placeholder form (<c>{{EHR:EHR01}}</c> and so on). A <c>refused</c> outcome is an EHRbase HTTP 400: it has no rows and
/// is not an oracle result.
/// </summary>
/// <param name="Id">The corpus id, which is also the file name.</param>
/// <param name="Query">The AQL as sent, with placeholders.</param>
/// <param name="Parameters">The query parameters as sent, with placeholders.</param>
/// <param name="Ordered">Whether the query had an ORDER BY; when false the generator sorted the rows, so their order carries no meaning.</param>
/// <param name="Outcome"><c>result</c>, <c>empty</c> or <c>refused</c>.</param>
/// <param name="ColumnNames">The response's column names, <c>#n</c> unless the query aliased the column.</param>
/// <param name="Rows">The response rows, with placeholders.</param>
/// <param name="ErrorMessage">The <c>message</c> of an HTTP error response; empty for a result.</param>
internal sealed record OracleCapture(
    string Id,
    string Query,
    IReadOnlyDictionary<string, JsonElement> Parameters,
    bool Ordered,
    string Outcome,
    IReadOnlyList<string> ColumnNames,
    IReadOnlyList<IReadOnlyList<JsonElement>> Rows,
    string ErrorMessage)
{
    /// <summary>Gets a value indicating whether EHRbase refused the query, so the capture holds no result set.</summary>
    public bool IsRefused => Outcome == "refused";

    /// <summary>Reads one capture file.</summary>
    public static OracleCapture Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        var parameters = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (root.TryGetProperty("query_parameters", out JsonElement sent))
        {
            foreach (JsonProperty parameter in sent.EnumerateObject())
            {
                parameters[parameter.Name] = parameter.Value.Clone();
            }
        }

        var columns = new List<string>();
        var rows = new List<IReadOnlyList<JsonElement>>();
        string errorMessage = string.Empty;
        if (root.TryGetProperty("response", out JsonElement response))
        {
            if (response.TryGetProperty("message", out JsonElement message) && message.ValueKind == JsonValueKind.String)
            {
                errorMessage = message.GetString()!;
            }

            if (response.TryGetProperty("columns", out JsonElement columnList))
            {
                columns.AddRange(columnList.EnumerateArray().Select(c => c.GetProperty("name").GetString()!));
            }

            if (response.TryGetProperty("rows", out JsonElement rowList))
            {
                rows.AddRange(rowList.EnumerateArray().Select(row => (IReadOnlyList<JsonElement>)[.. row.EnumerateArray().Select(c => c.Clone())]));
            }
        }

        return new OracleCapture(
            root.GetProperty("id").GetString()!,
            root.GetProperty("q").GetString()!,
            parameters,
            root.GetProperty("ordered").GetBoolean(),
            root.GetProperty("outcome").GetString()!,
            columns,
            rows,
            errorMessage);
    }
}
