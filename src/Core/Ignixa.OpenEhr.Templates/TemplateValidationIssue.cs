// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates;

/// <summary>A rejected value or unverifiable constraint, identified by an instance path and a stable code.</summary>
public sealed record TemplateValidationIssue(string Path, string Code, string Message)
{
    /// <summary>The exhausted validation limit, or <see cref="TemplateValidationLimitReason.None"/> for an ordinary finding.</summary>
    public TemplateValidationLimitReason LimitReason { get; internal init; }

    // Keep equality with issues constructed before limit metadata was available.
    public bool Equals(TemplateValidationIssue? other) =>
        ReferenceEquals(this, other) || (other is not null && Path == other.Path && Code == other.Code && Message == other.Message);

    public override int GetHashCode() => HashCode.Combine(Path, Code, Message);
}
