// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>A <c>type: model</c> or <c>type: extension</c> file.</summary>
/// <param name="Kind"><see cref="FhirConnectDocumentKind.Model"/> or <see cref="FhirConnectDocumentKind.Extension"/>.</param>
/// <param name="Grammar">The <c>grammar</c> header.</param>
/// <param name="Metadata">The <c>metadata</c> header.</param>
/// <param name="Spec">The <c>spec</c> header.</param>
/// <param name="Preprocessor">The <c>preprocessor</c> block, if any.</param>
/// <param name="Mappings">The top-level mappings, in file order; empty when absent.</param>
/// <param name="Location">The file and the position of its root.</param>
public sealed record ModelDocument(
    FhirConnectDocumentKind Kind,
    string Grammar,
    MappingMetadata Metadata,
    MappingSpec Spec,
    Preprocessor? Preprocessor,
    IReadOnlyList<Mapping> Mappings,
    SourceLocation Location) : FhirConnectDocument(Grammar, Metadata, Spec, Location)
{
    /// <inheritdoc/>
    public override FhirConnectDocumentKind Kind { get; } = Kind is FhirConnectDocumentKind.Model or FhirConnectDocumentKind.Extension
        ? Kind
        : throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "A model document is a model or an extension.");

    /// <summary>Gets an immutable snapshot of the list given at construction or by <c>with</c>.</summary>
    public IReadOnlyList<Mapping> Mappings { get; init => field = ModelList.Snapshot(value); } = ModelList.Snapshot(Mappings);
}
