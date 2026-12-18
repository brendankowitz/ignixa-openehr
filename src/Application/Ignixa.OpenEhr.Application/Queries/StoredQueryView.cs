// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// A stored query as the requests answer it (ITS-REST <c>QUERY_DEFINITION</c>).
/// </summary>
/// <param name="Name">The qualified name, as stored.</param>
/// <param name="Type">The query language, <c>AQL</c>.</param>
/// <param name="Version">The version, <c>major.minor.patch</c>.</param>
/// <param name="Saved">When the query was stored, in whole milliseconds.</param>
/// <param name="Q">The query text as stored.</param>
public sealed record StoredQueryView(string Name, string Type, string Version, DateTimeOffset Saved, string Q)
{
    internal static StoredQueryView From(StoredQueryRecord record) =>
        new(record.Name.Value, record.QueryType, record.Version.ToString(), record.Saved, record.Q);
}
