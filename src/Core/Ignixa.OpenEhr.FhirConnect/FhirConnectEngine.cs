// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Engine;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>
/// Runs loaded FHIR Connect mappings (contract C-FC@1). <see cref="ToFhir"/> maps a typed RM composition to FHIR R4
/// resources in a collection Bundle; every value goes through the data-type converters (C-DT@1), and everything that
/// is not carried is an issue. The semantics are listed in the FHIR Connect feature matrix
/// (docs/guides/fhir-connect-feature-matrix.md, "openEHR to FHIR engine (v0.1)").
/// </summary>
/// <remarks>The engine keeps no state between calls and the repository is immutable, so conversions may run concurrently.</remarks>
/// <param name="repository">The loaded mappings.</param>
/// <param name="converter">The data-type converter; <see cref="DataTypeConverter"/> when null.</param>
public sealed class FhirConnectEngine(FhirConnectRepository repository, IDataTypeConverter? converter = null)
{
    private readonly FhirConnectRepository _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    private readonly IDataTypeConverter _converter = converter ?? new DataTypeConverter();

    /// <summary>
    /// Maps <paramref name="composition"/> with the root context of <paramref name="templateId"/> to a collection Bundle
    /// (JSON). A template no root context maps, or several do, is fatal; so is a resource type the R4 schema does not
    /// have, or conversion options requesting a version other than R4. Anything else that cannot be carried is a
    /// warning, and the Bundle holds the rest.
    /// </summary>
    /// <exception cref="OperationCanceledException"><see cref="ToFhirContext.CancellationToken"/> was cancelled.</exception>
    public FhirConnectResult<JsonObject> ToFhir(Composition composition, string templateId, ToFhirContext context)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(templateId);
        ArgumentNullException.ThrowIfNull(context);
        context.CancellationToken.ThrowIfCancellationRequested();

        if (context.ConversionOptions.FhirVersion != FhirVersion.R4)
        {
            var issue = new FhirConnectIssue(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedFhirVersion,
                "The openEHR to FHIR engine requires R4 conversion options.", string.Empty, 0, 0, string.Empty);
            return new FhirConnectResult<JsonObject>(null, Fidelity.Unmapped, [issue]);
        }

        var run = new ToFhirRun(composition, _converter, context, _repository.MaxDepth);
        JsonObject? bundle = null;
        if (_repository.TryGetRootContextByTemplateId(templateId, out var resolved, out var ambiguity))
        {
            bundle = run.Run(resolved);
        }
        else
        {
            run.Issues.Add(ambiguity ?? new FhirConnectIssue(
                FhirConnectIssueSeverity.Fatal,
                FhirConnectIssueCodes.TemplateNotFound,
                $"no root context maps the template id '{MessageText.Excerpt(templateId)}'",
                string.Empty,
                0,
                0,
                string.Empty));
        }

        FhirConnectIssue[] issues = [.. run.Issues];
        var fatal = issues.Any(issue => issue.Severity == FhirConnectIssueSeverity.Fatal);
        var fidelity = fatal || issues.Any(issue => issue.DataTypeIssue is { Severity: ConversionIssueSeverity.Fatal }) ? Fidelity.Unmapped
            : issues.Length > 0 ? Fidelity.Lossy
            : Fidelity.Lossless;
        return new FhirConnectResult<JsonObject>(fatal ? null : bundle, fidelity, issues);
    }
}
