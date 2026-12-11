// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.Serialization.SourceNodes;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// Reads the source of a FHIR → openEHR conversion (C-FC@1 <c>ToOpenEhr(ResourceJsonNode, …)</c>, ADR 2612 decision 9):
/// <list type="bullet">
/// <item>Only a source explicitly tagged FHIR R4 is read. An untagged (null or unspecified) source is not assumed to be
/// R4; it is rejected like R5, with a fatal <c>unsupported-fhir-version</c>.</item>
/// <item>A Bundle is the root of the source view; any other resource is the one entry of a virtual collection Bundle (D4),
/// so a Bundle-start mapping reads a bare Observation and its Bundle form alike.</item>
/// <item>The supplied JSON is admitted into a private snapshot (<see cref="SourceAdmission"/>) and read as typed R4
/// elements (<c>ResourceJsonNode.ToElement</c> with the Ignixa.Specification R4 schema) through Ignixa.FhirPath.</item>
/// </list>
/// The caller's JSON is never changed, and later changes to it do not reach the source.
/// </summary>
internal static class FhirSourceReader
{
    private const string UnsupportedVersionMessage = "the FHIR to openEHR direction reads only a source explicitly tagged FHIR R4";

    /// <summary>Reads <paramref name="source"/>. Never throws for any content; problems are positioned, value-free issues of the result.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static FhirSource Read(ResourceJsonNode source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new SourceDiagnostics();
        if (source.FhirVersion != FhirVersion.R4)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedFhirVersion, UnsupportedVersionMessage, null, Fidelity.Unmapped);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        var json = ((IMutableJsonNode)source).MutableNode;
        if (SourceAdmission.ResourceTypeOf(json) is not { } rootType)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InvalidValue, SourceAdmission.NotAResourceMessage, SourcePath.Unknown, Fidelity.Unmapped);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        var bareType = rootType == "Bundle" ? null : rootType;
        var admission = new SourceAdmission(diagnostics, bareType, cancellationToken);
        var root = admission.AdmitResource(json, bareType is null ? "Bundle" : SourcePath.BareEntry, bareType ?? "Bundle");
        if (bareType is null)
        {
            return root is null ? FhirSource.Empty(diagnostics, cancellationToken) : new FhirSource(root, root.Entries, admission.Resources, diagnostics, null, cancellationToken);
        }

        JsonObject view = new() { ["resourceType"] = "Bundle", ["type"] = "collection" };
        if (root is not null)
        {
            view["entry"] = new JsonArray(new JsonObject { ["resource"] = root.Json });
        }

        var bundle = new SourceResource(-1, "Bundle", view, "Bundle", root is null ? [] : [root]);
        return new FhirSource(bundle, bundle.Entries, admission.Resources, diagnostics, bareType, cancellationToken);
    }
}
