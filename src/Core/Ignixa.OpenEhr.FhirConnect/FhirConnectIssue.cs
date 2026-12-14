// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using Ignixa.OpenEhr.Fhir.DataTypes;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>A positioned problem found while loading a FHIR Connect file, writing the FHIR resources a mapping produces, or running a mapping.</summary>
/// <param name="Severity">The load, write or mapping outcome; see <see cref="FhirConnectIssueSeverity"/>. Only a fatal mapping issue makes the whole result null.</param>
/// <param name="Code">One of <see cref="FhirConnectIssueCodes"/>.</param>
/// <param name="Message">Human-readable description. It never contains more than a short excerpt of the file, and never a clinical value.</param>
/// <param name="File">The source path exactly as supplied by the caller (for a write or mapping issue, the file of the mapping); empty for <see cref="FhirConnectIssueCodes.TemplateNotFound"/>, which has no file.</param>
/// <param name="Line">1-based line of the offending key (or of the node when it has no key; for a write or mapping issue, of the mapping); 0 when there is no file.</param>
/// <param name="Column">1-based column of the offending key (or of the node when it has no key; for a write or mapping issue, of the mapping); 0 when there is no file.</param>
/// <param name="Pointer">JSON Pointer of the offending node, for example <c>/mappings/3/link</c>; empty for the document root and for write and mapping issues.</param>
/// <param name="FeatureId">The <see cref="FhirConnectFeatures"/> id when <paramref name="Code"/> is <see cref="FhirConnectIssueCodes.UnsupportedFeature"/>.</param>
/// <param name="FhirPath">For a write or mapping issue, the FHIR path being written, from the resource root (for example <c>Observation.component.code</c>), or the mapping's <c>with.fhir</c> when it was not resolved; null for load issues.</param>
/// <param name="OpenEhrPath">For a mapping issue, the absolute archetype path of the openEHR occurrence being mapped, or the mapping's <c>with.openehr</c> when nothing was selected; null otherwise.</param>
/// <param name="MappingName">For a mapping issue, the <c>name</c> of the mapping; null otherwise.</param>
/// <param name="DataTypeIssue">
/// For <see cref="FhirConnectIssueCodes.DataType"/>, the data-type converter's issue with its own path, severity and
/// ledger row (a <see cref="ConversionIssueSeverity.Fatal"/> one means that value was not mapped; it does not reject the
/// result). Its message is a fixed category, not the converter's text, which may quote the source value.
/// </param>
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
    string? FhirPath = null,
    string? OpenEhrPath = null,
    string? MappingName = null,
    ConversionIssue? DataTypeIssue = null)
{
    /// <summary>
    /// Gets what the issue is about (DECISION F-11.10a, F130): <see cref="FhirConnectIssueCategory.Configuration"/> for
    /// the mappings, the template or the call's arguments, <see cref="FhirConnectIssueCategory.SourceData"/> for source
    /// content not carried or carried with a loss, <see cref="FhirConnectIssueCategory.Limit"/> for a per-call bound. Every
    /// load issue is <see cref="FhirConnectIssueCategory.Configuration"/>, and every FHIR → openEHR issue is classified
    /// where it is reported, so a configuration diagnostic (a target the template never declares, a misspelt path) is never
    /// mistaken for lost data even though both can make the result <see cref="Fidelity.Unmapped"/>. openEHR → FHIR issues
    /// are <see cref="FhirConnectIssueCategory.Unclassified"/> in v0.1, except <see cref="FhirConnectIssueCodes.AmbiguousTemplate"/>,
    /// which is built at the loaded root contexts' positions as a load issue is, and is
    /// <see cref="FhirConnectIssueCategory.Configuration"/> in both directions.
    /// </summary>
    public FhirConnectIssueCategory Category { get; init; }
}
