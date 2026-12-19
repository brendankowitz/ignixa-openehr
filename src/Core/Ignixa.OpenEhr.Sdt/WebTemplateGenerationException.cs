// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Thrown when a web template cannot be generated or written: a limit was exceeded or a reference could not be
/// resolved. No partial web template or document is ever produced.
/// </summary>
public sealed class WebTemplateGenerationException : Exception
{
    internal WebTemplateGenerationException(WebTemplateIssue issue)
        : base(issue.Message) => Issue = issue;

    /// <summary>Gets the reason, with a stable code and a fixed message that contains no template text.</summary>
    public WebTemplateIssue Issue { get; }
}
