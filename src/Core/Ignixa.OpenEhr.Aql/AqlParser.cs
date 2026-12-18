// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Parsing;

namespace Ignixa.OpenEhr.Aql;

/// <summary>Parses the supported AQL 1.1 subset into an <see cref="AqlQuery"/>.</summary>
public static class AqlParser
{
    /// <summary>Longest accepted query text, in UTF-16 code units.</summary>
    public const int MaxQueryLength = 65_536;

    /// <summary>
    /// Deepest accepted nesting. Each of these counters is separate, starts at zero and is capped at this value:
    /// the FROM containment tree (parentheses and CONTAINS); a WHERE condition (parentheses, NOT and function calls,
    /// including those in MATCHES); the function calls of one SELECT column; and predicates nested in predicate
    /// paths, counted from each identified path (a FROM class predicate is its first level). Different counters do
    /// not add up. AND/OR chains and path, column, and list lengths are flat and not depth-limited.
    /// </summary>
    public const int MaxNestingDepth = 32;

    /// <summary>
    /// Parses <paramref name="text"/>. Never throws for malformed input: the first syntax, unsupported-construct,
    /// or limit problem is returned as the only issue; a query that parses is then checked semantically and every
    /// semantic issue is returned. A failure inside the parser that no input should be able to cause is a defect and
    /// surfaces as <see cref="InvalidOperationException"/>, not as an issue about the text. Thread-safe.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public static AqlParseResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxQueryLength)
        {
            return new AqlParseResult(null, [new AqlIssue(
                AqlIssueKind.LimitExceeded,
                $"The query is {text.Length} characters long; the maximum is {MaxQueryLength}.",
                new AqlPosition(1, 1))]);
        }

        return AqlGrammar.Parse(text);
    }
}
