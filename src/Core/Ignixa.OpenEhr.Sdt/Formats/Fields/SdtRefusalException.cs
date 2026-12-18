// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Sdt.Formats.Fields;

/// <summary>
/// Unwinds a FLAT or STRUCTURED operation at its first refusal. Thrown and caught only inside this library's format
/// entry points; it never reaches callers. Its message is the issue's fixed message and it carries no input text.
/// </summary>
[SuppressMessage("Design", "CA1064:Exceptions should be public", Justification = "Internal unwinding signal; always caught by the format entry point and returned as an SdtIssue.")]
internal sealed class SdtRefusalException(SdtIssue issue) : Exception(issue.Message)
{
    public SdtIssue Issue { get; } = issue;
}
