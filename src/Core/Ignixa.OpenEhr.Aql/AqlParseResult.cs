// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql;

/// <summary>
/// The outcome of <see cref="AqlParser.Parse(string)"/>: either a query with no issues, or no query and at least
/// one issue. Every issue is an error.
/// </summary>
public sealed record AqlParseResult
{
    public AqlParseResult(AqlQuery? query, ImmutableArray<AqlIssue> issues)
    {
        if (issues.IsDefault || (query is null) == issues.IsEmpty)
        {
            throw new ArgumentException("A parse result holds either a query or issues, never both or neither.", nameof(issues));
        }

        Query = query;
        Issues = issues;
    }

    public AqlQuery? Query { get; }

    public ImmutableArray<AqlIssue> Issues { get; }

    [MemberNotNullWhen(true, nameof(Query))]
    public bool IsSuccess => Query is not null;
}
