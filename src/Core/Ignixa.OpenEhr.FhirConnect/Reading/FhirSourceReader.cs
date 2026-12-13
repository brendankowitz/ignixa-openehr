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
/// <item>The supplied JSON is measured (<see cref="SourceWireMeasure"/>) and admitted into a private snapshot
/// (<see cref="SourceAdmission"/>) within the per-call <see cref="SourceLimits"/>, and read as typed R4 elements
/// (<c>ResourceJsonNode.ToElement</c> with the Ignixa.Specification R4 schema) through Ignixa.FhirPath.</item>
/// <item>Resources that positively name different subjects reject the whole source (D4).</item>
/// </list>
/// The caller's JSON is never changed, and later changes to it do not reach the source.
/// </summary>
internal static class FhirSourceReader
{
    private const string UnsupportedVersionMessage = "the FHIR to openEHR direction reads only a source explicitly tagged FHIR R4";
    private const string MixedSubjectsMessage = "the resources of the source name more than one subject, so none of them is read";
    private const string UnreadableMessage = "the source holds a value without a JSON form, so none of it is read";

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

        if (((IMutableJsonNode)source).MutableNode is not { } json)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InvalidValue, SourceAdmission.NotAResourceMessage, SourcePath.Unknown, Fidelity.Unmapped);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        switch (SourceWireMeasure.Measure(json))
        {
            case SourceWireMeasure.Outcome.TooLarge:
                diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit,
                    $"the source is larger than {SourceLimits.MaxSourceBytes / (1024 * 1024)} MiB of UTF-8 JSON, so none of it is read", SourcePath.Unknown, Fidelity.Unmapped);
                return FhirSource.Empty(diagnostics, cancellationToken);
            case SourceWireMeasure.Outcome.TooDeep:
                diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit,
                    $"the source nests JSON deeper than {SourceLimits.MaxDepth} levels, so none of it is read", SourcePath.Unknown, Fidelity.Unmapped);
                return FhirSource.Empty(diagnostics, cancellationToken);
            case SourceWireMeasure.Outcome.Unreadable:
                diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InvalidValue, UnreadableMessage, SourcePath.Unknown, Fidelity.Unmapped);
                return FhirSource.Empty(diagnostics, cancellationToken);
        }

        if (SourceAdmission.ResourceTypeOf(json) is not { } rootType)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InvalidValue, SourceAdmission.NotAResourceMessage, SourcePath.Unknown, Fidelity.Unmapped);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        var bareType = rootType == "Bundle" ? null : rootType;
        var admission = new SourceAdmission(diagnostics, bareType, cancellationToken);
        var root = admission.AdmitRoot(json, bareType is null ? "Bundle" : SourcePath.BareEntry, bareType ?? "Bundle");
        if (admission.Exceeded)
        {
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        FhirSource read;
        if (bareType is null)
        {
            if (root is null)
            {
                return FhirSource.Empty(diagnostics, cancellationToken);
            }

            read = new FhirSource(root, admission.Resources, diagnostics, null, cancellationToken);
        }
        else
        {
            JsonObject view = new() { ["resourceType"] = "Bundle", ["type"] = "collection" };
            if (root is not null)
            {
                view["entry"] = new JsonArray(new JsonObject { ["resource"] = root.Json });
            }

            var bundle = new SourceResource(-1, "Bundle", view, "Bundle", root is null ? [] : [new SourceEntry(0, root, null, false, null, null, false)]);
            root?.JoinParent(bundle, SourceResourceRole.Entry);
            read = new FhirSource(bundle, admission.Resources, diagnostics, bareType, cancellationToken);
        }

        switch (read.CheckSubjects())
        {
            case SubjectCheck.Several:
                // D4: one conversion reads one person's data. No subject is chosen and no subset is read.
                diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InvalidValue, MixedSubjectsMessage,
                    SourcePath.ForDiagnostics("Bundle.entry", bareType), Fidelity.Unmapped);
                return FhirSource.Empty(diagnostics, cancellationToken);
            case SubjectCheck.TooMuchWork:
                diagnostics.Add(FhirConnectIssueSeverity.Error, FhirConnectIssueCodes.InputLimit,
                    $"the subjects of the source cannot be compared within {SourceLimits.MaxWork} steps, so one subject is not established and none of it is read",
                    SourcePath.ForDiagnostics("Bundle.entry", bareType), Fidelity.Unmapped);
                return FhirSource.Empty(diagnostics, cancellationToken);
        }

        return read;
    }
}
