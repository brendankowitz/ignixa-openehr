// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>
/// The immutable state the binding visitor threads through one key: where it is (key part, occurrence, phase) and what
/// it has bound so far. Each visit returns a new state; the shared ledger in <see cref="Context"/> is the only thing
/// that changes underneath.
/// </summary>
/// <param name="Context">The operation's scope.</param>
/// <param name="Index">The call's template lookup.</param>
/// <param name="Field">The field being bound.</param>
/// <param name="DocumentRoot">The root spelling earlier fields fixed, or <see langword="null"/> for the first composition field.</param>
internal sealed record SdtBindingState(SdtContext Context, SdtTemplateIndex Index, SdtField Field, string? DocumentRoot)
{
    /// <summary>Gets the key part being visited: 0 the root or context field, then each segment, then the suffixes.</summary>
    public int Part { get; init; }

    /// <summary>Gets the deepest occurrence bound so far, or <see langword="null"/> at the composition.</summary>
    public SdtBoundOccurrence? Occurrence { get; init; }

    /// <summary>Gets the root as the key spells it.</summary>
    public string? RootName { get; init; }

    /// <summary>Gets a value indicating whether the root is spelled with the root archetype's term.</summary>
    public bool UsesArchetypeRoot { get; init; }

    public SdtBindingPhase Phase { get; init; }

    public SdtBoundTarget Target { get; init; }

    /// <summary>Gets the registered RM attribute bound by an <c>_</c> segment or <c>history_origin</c>.</summary>
    public string? Attribute { get; init; }

    public int? AttributeIndex { get; init; }

    /// <summary>Gets the key span of the segment that bound <see cref="Attribute"/>.</summary>
    public SdtSpan AttributeSpan { get; init; }

    /// <summary>Gets where the index of <see cref="Attribute"/> is spelled, or would be.</summary>
    public SdtSpan AttributeIndexSpan { get; init; }

    /// <summary>Gets the route step to an observation's history, for <see cref="SdtBoundTarget.History"/>.</summary>
    public WebTemplateRouteStep? History { get; init; }

    /// <summary>Gets the zero-based segment where the descriptor-owned sub-path starts, or -1.</summary>
    public int TailStart { get; init; } = -1;

    /// <summary>Gets the type the sub-path starts from, or <see langword="null"/> when no segment may follow the bound part.</summary>
    public SdtTailType? TailType { get; init; }

    /// <summary>Gets the bound composition field, once the key is complete.</summary>
    public SdtBoundField? Bound { get; init; }

    /// <summary>Gets the bound context field, once the key is complete.</summary>
    public SdtStagedContextField? ContextField { get; init; }

    /// <summary>Gets the node of <see cref="Occurrence"/>, or the template's root.</summary>
    public WebTemplateNode Node => Occurrence?.Node ?? Context.Template.Tree;

    /// <summary>Gets the property visit of the current part.</summary>
    public int Ordinal => Field.OrdinalOf(Part);

    /// <summary>A refusal at the current part, located at <see cref="Occurrence"/>.</summary>
    public SdtRefusalException Refuse(string code, string message, SdtIssueKind? kind = null, SdtSpan? span = null) =>
        SdtRefusals.Refuse(code, message, Ordinal, SdtRmPath.Of(Occurrence), kind, span);
}
