// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>A positioned problem found while loading a FHIR Connect file or while writing the FHIR resources a mapping produces.</summary>
/// <param name="Severity">Whether the file (or, when writing, the resource) is rejected (<see cref="FhirConnectIssueSeverity.Fatal"/>) or only warned about.</param>
/// <param name="Code">One of <see cref="FhirConnectIssueCodes"/>.</param>
/// <param name="Message">Human-readable description. It never contains more than a short excerpt of the file.</param>
/// <param name="File">The source path exactly as supplied by the caller (for a write issue, the file of the mapping that wrote).</param>
/// <param name="Line">1-based line of the offending key (or of the node when it has no key; for a write issue, of the mapping).</param>
/// <param name="Column">1-based column of the offending key (or of the node when it has no key; for a write issue, of the mapping).</param>
/// <param name="Pointer">JSON Pointer of the offending node, for example <c>/mappings/3/link</c>; empty for the document root and for write issues.</param>
/// <param name="FeatureId">The <see cref="FhirConnectFeatures"/> id when <paramref name="Code"/> is <see cref="FhirConnectIssueCodes.UnsupportedFeature"/>.</param>
/// <param name="FhirPath">For a write issue, the FHIR path being written, from the resource root (for example <c>Observation.component.code</c>); null for load issues.</param>
public sealed record FhirConnectIssue(
    FhirConnectIssueSeverity Severity,
    string Code,
    string Message,
    string File,
    int Line,
    int Column,
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "A JSON Pointer (RFC 6901), not a memory pointer.")]
    string Pointer,
    string? FeatureId = null,
    string? FhirPath = null);
