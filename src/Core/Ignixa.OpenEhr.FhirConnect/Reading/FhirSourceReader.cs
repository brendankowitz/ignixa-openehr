// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Text.Json;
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
/// <item>Two ingresses: raw UTF-8 (or a <see cref="JsonElement"/>), measured by a streaming pass before any DOM is
/// built, which a host serving untrusted requests uses; and a <see cref="ResourceJsonNode"/>, whose tree is measured as
/// given. A node the caller parsed lazily is expanded when measured, so bounding that parse is the caller's
/// responsibility, as on the Bundle writer's side.</item>
/// <item>Resources that positively name different subjects reject the whole source (D4).</item>
/// </list>
/// The caller's JSON is never changed, and later changes to it do not reach the source.
/// </summary>
internal static class FhirSourceReader
{
    private const string UnsupportedVersionMessage = "the FHIR to openEHR direction reads only a source explicitly tagged FHIR R4";
    private const string MixedSubjectsMessage = "the resources of the source name more than one subject, so none of them is read";
    private const string UnreadableSubjectMessage = "a subject or patient of the source, the resource one names, or an identifier of that resource cannot be read, so one subject is not established and none of the source is read";
    private const string UnreadableMessage = "the source holds a value without a JSON form, so none of it is read";
    private const string NotJsonMessage = "the source is not one well-formed JSON value, so none of it is read";

    /// <summary>
    /// Reads a source supplied as raw UTF-8 JSON (the additive raw ingress of C-FC@1: a host passes the request body as
    /// received). At most 8 MiB including formatting is scanned in one forward <see cref="Utf8JsonReader"/> pass against the 4 MiB compact size, depth and
    /// value caps before any DOM is built, so input past a cap is refused without allocating for it; only then is the
    /// source parsed and read as <see cref="Read(ResourceJsonNode, CancellationToken)"/> reads it. Never throws for any
    /// content.
    /// </summary>
    /// <param name="utf8Json">One JSON value; only whitespace may follow it. Keep the memory unchanged until the read returns.</param>
    /// <param name="fhirVersion">The release the caller asserts; only <see cref="FhirVersion.R4"/> is read.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <param name="protection">The label policy reads enforce (see <see cref="SourceProtection"/>); null reads labelled resources like any other.</param>
    public static FhirSource Read(ReadOnlyMemory<byte> utf8Json, FhirVersion? fhirVersion, CancellationToken cancellationToken, SourceProtection? protection = null) =>
        ReadUtf8(utf8Json.Span, fhirVersion, protection, cancellationToken);

    /// <summary>
    /// Reads a source supplied as a <see cref="JsonElement"/>: its raw UTF-8 is measured and read as
    /// <see cref="Read(ReadOnlyMemory{byte}, FhirVersion?, CancellationToken)"/> reads raw input. Only the element's own
    /// bytes are measured, not the document that holds it, whose parse the caller owns and must bound.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="json"/> is the default (undefined) element.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <param name="protection">The label policy reads enforce; null reads labelled resources like any other.</param>
    public static FhirSource Read(JsonElement json, FhirVersion? fhirVersion, CancellationToken cancellationToken, SourceProtection? protection = null)
    {
        if (json.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException("The JSON element has no value.", nameof(json));
        }

        return ReadUtf8(JsonMarshal.GetRawUtf8Value(json), fhirVersion, protection, cancellationToken);
    }

    private static FhirSource ReadUtf8(ReadOnlySpan<byte> utf8, FhirVersion? fhirVersion, SourceProtection? protection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new SourceDiagnostics();
        if (fhirVersion != FhirVersion.R4)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnsupportedFhirVersion, UnsupportedVersionMessage, null, Fidelity.Unmapped);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        if (Refused(SourceWireMeasure.Measure(utf8), NotJsonMessage, diagnostics))
        {
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        // Within every cap, so the DOM built here is bounded by them.
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(utf8, documentOptions: new JsonDocumentOptions { MaxDepth = SourceLimits.MaxDepth });
        }
        catch (JsonException)
        {
            node = null;
        }

        if (node is not JsonObject json)
        {
            diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, node is null ? NotJsonMessage : SourceAdmission.NotAResourceMessage, SourcePath.Unknown);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        return AdmitMeasured(json, diagnostics, protection, cancellationToken);
    }

    // Reports a measure past a cap, or that cannot be established (positioned at Resource); false when it fits.
    private static bool Refused(SourceWireMeasure.Outcome outcome, string unreadableMessage, SourceDiagnostics diagnostics)
    {
        var (category, code, message) = outcome switch
        {
            SourceWireMeasure.Outcome.TooLarge => (FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit, $"the source is larger than {SourceLimits.MaxSourceBytes / (1024 * 1024)} MiB of UTF-8 JSON, so none of it is read"),
            SourceWireMeasure.Outcome.RawTooLarge => (FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit, $"the raw source including formatting is larger than {SourceLimits.MaxRawBytes / (1024 * 1024)} MiB, so none of it is read"),
            SourceWireMeasure.Outcome.TooDeep => (FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit, $"the source nests JSON deeper than {SourceLimits.MaxDepth} levels, so none of it is read"),
            SourceWireMeasure.Outcome.TooManyValues => (FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit, $"the source has more than {SourceLimits.MaxNodes} JSON values, so none of it is read"),
            SourceWireMeasure.Outcome.Unreadable => (FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, unreadableMessage),
            _ => (FhirConnectIssueCategory.Unclassified, null, null),
        };
        if (code is null)
        {
            return false;
        }

        diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, category, code, message!, SourcePath.Unknown);
        return true;
    }

    /// <summary>
    /// Reads <paramref name="source"/>, measuring its tree as given. Never throws for any content; problems are
    /// positioned, value-free issues of the result. A container the caller parsed lazily (<c>JsonNode.Parse</c>) is
    /// expanded when it is measured: the caller must bound the size and depth of untrusted text before parsing it, or use
    /// <see cref="Read(ReadOnlyMemory{byte}, FhirVersion?, CancellationToken)"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <param name="protection">The label policy reads enforce; null reads labelled resources like any other.</param>
    public static FhirSource Read(ResourceJsonNode source, CancellationToken cancellationToken, SourceProtection? protection = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new SourceDiagnostics();
        if (source.FhirVersion != FhirVersion.R4)
        {
            diagnostics.Add(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.UnsupportedFhirVersion, UnsupportedVersionMessage, null, Fidelity.Unmapped);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        if (((IMutableJsonNode)source).MutableNode is not { } json)
        {
            diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, SourceAdmission.NotAResourceMessage, SourcePath.Unknown);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        if (Refused(SourceWireMeasure.Measure(json), UnreadableMessage, diagnostics))
        {
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        return AdmitMeasured(json, diagnostics, protection, cancellationToken);
    }

    // Both ingresses reach admission with the size, depth and value count already established.
    private static FhirSource AdmitMeasured(JsonObject json, SourceDiagnostics diagnostics, SourceProtection? protection, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SourceAdmission.ResourceTypeOf(json) is not { } rootType)
        {
            diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, SourceAdmission.NotAResourceMessage, SourcePath.Unknown);
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        var bareType = rootType == "Bundle" ? null : rootType;
        var admission = new SourceAdmission(diagnostics, bareType, cancellationToken);
        var root = admission.AdmitRoot(json, bareType is null ? "Bundle" : SourcePath.BareEntry, bareType ?? "Bundle");
        // A root admission refused (its identity, metadata or contained resources have no R4 JSON form, reported as the
        // source's refusal) is refused as a whole, a bare resource as much as a Bundle: nothing of it may be walked.
        if (admission.Exceeded || root is null)
        {
            return FhirSource.Empty(diagnostics, cancellationToken);
        }

        FhirSource read;
        if (bareType is null)
        {
            read = new FhirSource(root, admission.Resources, diagnostics, null, cancellationToken, protection, admission.Rejections);
        }
        else
        {
            JsonObject view = new() { ["resourceType"] = "Bundle", ["type"] = "collection", ["entry"] = new JsonArray(new JsonObject { ["resource"] = root.Json }) };
            var bundle = new SourceResource(-1, "Bundle", view, "Bundle", [new SourceEntry(0, root, null, false, null, null, false)]);
            root.JoinParent(bundle, SourceResourceRole.Entry);
            read = new FhirSource(bundle, admission.Resources, diagnostics, bareType, cancellationToken, protection, admission.Rejections);
        }

        switch (read.CheckSubjects())
        {
            case SubjectCheck.Withheld:
                diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.ResourceWithheld,
                    "one subject cannot be established without withheld evidence, so none of the source is read", SourcePath.ForDiagnostics("Bundle.entry", bareType));
                return FhirSource.Empty(diagnostics, cancellationToken);
            case SubjectCheck.Several:
                // D4: one conversion reads one person's data. No subject is chosen and no subset is read.
                diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, MixedSubjectsMessage,
                    SourcePath.ForDiagnostics("Bundle.entry", bareType));
                return FhirSource.Empty(diagnostics, cancellationToken);
            case SubjectCheck.TooMuchWork:
                diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.Limit, FhirConnectIssueCodes.InputLimit,
                    $"the subjects of the source cannot be compared within {SourceLimits.MaxWork} steps and {SourceLimits.MaxDereferences} reference resolutions, so one subject is not established and none of it is read",
                    SourcePath.ForDiagnostics("Bundle.entry", bareType));
                return FhirSource.Empty(diagnostics, cancellationToken);
            case SubjectCheck.Unreadable:
                diagnostics.AddRefusal(FhirConnectIssueSeverity.Error, FhirConnectIssueCategory.SourceData, FhirConnectIssueCodes.InvalidValue, UnreadableSubjectMessage,
                    SourcePath.ForDiagnostics("Bundle.entry", bareType));
                return FhirSource.Empty(diagnostics, cancellationToken);
        }

        return read;
    }
}
