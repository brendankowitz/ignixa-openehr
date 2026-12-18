// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>One stored query definition, as <c>GET /definition/query</c> returns it.</summary>
public sealed class OpenEhrStoredQuery
{
    private OpenEhrStoredQuery(JsonElement obj)
    {
        Name = RestJson.RequiredString(obj, "name");
        Type = RestJson.RequiredString(obj, "type");
        Version = RestJson.RequiredString(obj, "version");
        Saved = RestJson.RequiredDateTimeOffset(obj, "saved");
        Query = RestJson.RequiredString(obj, "q");
    }

    /// <summary>The qualified query name, for example <c>org.openehr::compositions</c>.</summary>
    public string Name { get; }

    /// <summary>The query language, <c>AQL</c>.</summary>
    public string Type { get; }

    /// <summary>The semantic version of this definition, for example <c>1.0.0</c>.</summary>
    public string Version { get; }

    /// <summary>When the version was stored.</summary>
    public DateTimeOffset Saved { get; }

    /// <summary>The query text (<c>q</c>).</summary>
    public string Query { get; }

    internal static OpenEhrStoredQuery Parse(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return new OpenEhrStoredQuery(RestJson.Object(document.RootElement, "a stored query"));
    }

    internal static IReadOnlyList<OpenEhrStoredQuery> ParseList(byte[] utf8Json)
    {
        using JsonDocument document = JsonDocument.Parse(utf8Json);
        return [.. RestJson.Array(document.RootElement, "the stored query list").EnumerateArray().Select(e => new OpenEhrStoredQuery(RestJson.Object(e, "a stored query")))];
    }
}
