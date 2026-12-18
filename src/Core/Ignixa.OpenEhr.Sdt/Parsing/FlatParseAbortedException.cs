// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Sdt.Parsing;

/// <summary>
/// Unwinds a committed grammar at its first error. Thrown and caught only inside the parse entry points of this
/// library; it never reaches callers. Its message is the issue's fixed message.
/// </summary>
[SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "Internal unwinding signal; always caught by the parse entry point and returned as an SdtIssue.")]
internal sealed class FlatParseAbortedException(SdtIssue issue) : Exception(issue.Message)
{
    public SdtIssue Issue { get; } = issue;
}
