// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// Thrown when a composition cannot be written as FLAT or STRUCTURED: no output is produced. The message is the fixed
/// message of <see cref="Issue"/>; no data of the composition appears in it, and there is no inner exception.
/// </summary>
public sealed class SdtWriteException : Exception
{
    /// <summary>Creates the exception for <paramref name="issue"/>.</summary>
    /// <param name="issue">The error that refused the write.</param>
    public SdtWriteException(SdtIssue issue)
        : base((issue ?? throw new ArgumentNullException(nameof(issue))).Message)
    {
        Issue = issue;
    }

    /// <summary>Gets the error that refused the write.</summary>
    public SdtIssue Issue { get; }
}
