// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>The outcome of reading one file: the typed document, or null when any issue is fatal (the file is rejected).</summary>
internal sealed record DocumentReadResult(FhirConnectDocument? Document, IReadOnlyList<FhirConnectIssue> Issues)
{
    /// <summary>Gets the YAML positions of the file's nodes; set when the document type was readable.</summary>
    public SourcePositions? Positions { get; init; }

    /// <summary>
    /// Gets the <c>type</c> and <c>metadata.name</c> the file declares, when both are readable, even if the file is
    /// rejected: a context depending on that name is then reported as depending on a rejected file.
    /// </summary>
    public (FhirConnectDocumentKind Kind, string Name)? Declared { get; init; }
}
