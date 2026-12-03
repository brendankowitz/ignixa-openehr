// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Parsing;

namespace Ignixa.OpenEhr.Aql;

/// <summary>Parses the supported AQL 1.1 subset into an <see cref="AqlQuery"/>.</summary>
public static class AqlParser
{
    /// <summary>Longest accepted query text, in UTF-16 code units.</summary>
    public const int MaxQueryLength = 65_536;

    /// <summary>
    /// Deepest accepted nesting, applied separately to parentheses, NOT, and CONTAINS combined, and to predicates
    /// nested in predicate paths. AND/OR chains and path, column, and list lengths are flat and not depth-limited.
    /// </summary>
    public const int MaxNestingDepth = 32;

    /// <summary>
    /// Parses <paramref name="text"/>. Never throws for malformed input: the first syntax, unsupported-construct,
    /// or limit problem is returned as the only issue; a query that parses is then checked semantically and every
    /// semantic issue is returned. Thread-safe.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static AqlParseResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxQueryLength)
        {
            return Failed(new AqlIssue(
                AqlIssueKind.LimitExceeded,
                $"The query is {text.Length} characters long; the maximum is {MaxQueryLength}.",
                new AqlPosition(1, 1)));
        }

        AqlQuery query;
        try
        {
            query = new AqlQueryParser(text).ParseQuery();
        }
        catch (ParseAbortedException aborted)
        {
            return Failed(aborted.Issue);
        }

        ImmutableArray<AqlIssue> issues = AqlSemantics.Check(query);
        return issues.IsEmpty ? new AqlParseResult(query, issues) : new AqlParseResult(null, issues);
    }

    private static AqlParseResult Failed(AqlIssue issue) => new AqlParseResult(null, [issue]);
}
