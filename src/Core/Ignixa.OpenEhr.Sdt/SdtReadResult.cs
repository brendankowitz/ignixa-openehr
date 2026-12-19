// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Sdt;

/// <summary>
/// The outcome of reading a FLAT or STRUCTURED composition: the composition with any warnings, or exactly one
/// <see cref="SdtIssueSeverity.Error"/> issue and no composition. A read never returns a partial graph.
/// </summary>
/// <remarks>
/// The composition is checked only for mandatory RM attributes. Before persisting it, run <c>RmValidator.Validate</c>
/// and <c>TemplateValidator.Validate</c> against the source operational template: they check what a read does not,
/// including canonical fragments, aggregate cardinality, value constraints and lexical identifiers.
/// </remarks>
public sealed class SdtReadResult
{
    internal SdtReadResult(Composition composition, ImmutableArray<SdtIssue> warnings)
    {
        Composition = composition;
        Issues = warnings;
    }

    internal SdtReadResult(SdtIssue refusal)
    {
        Issues = [refusal];
    }

    /// <summary>Gets the composition, a fresh graph owned by the caller, or <see langword="null"/> when the read was refused.</summary>
    public Composition? Composition { get; }

    /// <summary>Gets the warnings of a successful read, or the single error that refused it.</summary>
    public ImmutableArray<SdtIssue> Issues { get; }

    /// <summary>Gets a value indicating whether the read produced a composition.</summary>
    [MemberNotNullWhen(true, nameof(Composition))]
    public bool IsSuccess => Composition is not null;
}
