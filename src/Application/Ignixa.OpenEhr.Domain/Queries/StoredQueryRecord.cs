// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Queries;

/// <summary>
/// A stored query as stored: one version of one named query. <see cref="Q"/> and <see cref="QueryType"/> are non-empty.
/// </summary>
public sealed record StoredQueryRecord
{
    /// <summary>Initializes a new instance of the <see cref="StoredQueryRecord"/> class.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="name"/>, <paramref name="queryType"/> or <paramref name="q"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="queryType"/> or <paramref name="q"/> is empty.</exception>
    public StoredQueryRecord(
        QualifiedQueryName name,
        QueryVersion version,
        string queryType,
        string q,
        DateTimeOffset saved)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentException.ThrowIfNullOrEmpty(queryType);
        ArgumentException.ThrowIfNullOrEmpty(q);
        Name = name;
        Version = version;
        QueryType = queryType;
        Q = q;
        Saved = saved;
    }

    /// <summary>Gets the qualified name; with <see cref="Version"/> the key within a tenant, the name compared ordinally.</summary>
    public QualifiedQueryName Name { get; }

    /// <summary>Gets the version; with <see cref="Name"/> the key within a tenant, compared numerically.</summary>
    public QueryVersion Version { get; }

    /// <summary>Gets the query language, <c>AQL</c> for every query the server accepts today.</summary>
    public string QueryType { get; }

    /// <summary>
    /// Gets the query text as submitted. Stores keep it character for character (CRLF, non-ASCII characters and
    /// surrogate pairs included); a SQL store must therefore use <c>nvarchar(max)</c>.
    /// </summary>
    public string Q { get; }

    /// <summary>
    /// Gets when the query was stored: a whole millisecond (the store handler truncates it), and stores keep millisecond
    /// precision, so a read returns what was added.
    /// </summary>
    public DateTimeOffset Saved { get; }
}
