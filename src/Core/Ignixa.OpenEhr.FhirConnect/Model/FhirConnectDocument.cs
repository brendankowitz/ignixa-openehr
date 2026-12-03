// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>One FHIR Connect file that passed every load check of its own (cross-file resolution is separate).</summary>
/// <param name="Grammar">The <c>grammar</c> header (always <see cref="FhirConnectFeatures.SupportedGrammar"/>).</param>
/// <param name="Metadata">The <c>metadata</c> header.</param>
/// <param name="Spec">The <c>spec</c> header.</param>
/// <param name="Location">The file and the position of its root.</param>
public abstract record FhirConnectDocument(string Grammar, MappingMetadata Metadata, MappingSpec Spec, SourceLocation Location)
{
    /// <summary>Gets the file type.</summary>
    public abstract FhirConnectDocumentKind Kind { get; }
}
