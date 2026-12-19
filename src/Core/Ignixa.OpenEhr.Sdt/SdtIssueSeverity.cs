// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Whether an <see cref="SdtIssue"/> refuses the operation or only reports an inference.</summary>
public enum SdtIssueSeverity
{
    /// <summary>The operation was refused; no result was produced.</summary>
    Error,

    /// <summary>The operation succeeded and the issue reports a default, inference or unused value.</summary>
    Warning,
}
