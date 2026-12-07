// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>A <c>type: context</c> file.</summary>
/// <param name="Grammar">The <c>grammar</c> header.</param>
/// <param name="Metadata">The <c>metadata</c> header.</param>
/// <param name="Spec">The <c>spec</c> header.</param>
/// <param name="Scope"><c>context.scope</c>; <see cref="ContextScope.Root"/> when absent.</param>
/// <param name="Profile"><c>context.profile</c>.</param>
/// <param name="Template"><c>context.template</c>.</param>
/// <param name="Archetypes">Model names (<c>metadata.name</c>) used by this context.</param>
/// <param name="Extensions">Extension names applied by this context, in order.</param>
/// <param name="Contexts">Sub-context names entered through <c>slotContext</c>.</param>
/// <param name="Start">The model name where mapping starts.</param>
/// <param name="Location">The file and the position of its root.</param>
public sealed record ContextDocument(
    string Grammar,
    MappingMetadata Metadata,
    MappingSpec Spec,
    ContextScope Scope,
    ContextProfile Profile,
    ContextTemplate Template,
    IReadOnlyList<string> Archetypes,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> Contexts,
    string Start,
    SourceLocation Location) : FhirConnectDocument(Grammar, Metadata, Spec, Location)
{
    /// <inheritdoc/>
    public override FhirConnectDocumentKind Kind => FhirConnectDocumentKind.Context;

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<string> Archetypes { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Archetypes);

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<string> Extensions { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Extensions);

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<string> Contexts { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Contexts);
}
