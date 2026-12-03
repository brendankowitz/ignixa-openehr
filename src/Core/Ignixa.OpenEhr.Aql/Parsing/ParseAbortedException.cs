// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Unwinds the recursive-descent parser at the first error. Thrown and caught only within
/// <see cref="AqlParser.Parse(string)"/>; it never reaches callers.
/// </summary>
[SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "Internal unwinding signal; always caught inside AqlParser.Parse and converted to an AqlIssue.")]
internal sealed class ParseAbortedException : Exception
{
    public ParseAbortedException(AqlIssue issue)
        : base(issue.Message)
    {
        Issue = issue;
    }

    public AqlIssue Issue { get; }
}
