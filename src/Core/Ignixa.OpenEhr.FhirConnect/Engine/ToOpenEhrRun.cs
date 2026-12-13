// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Fhir.DataTypes;
using Ignixa.OpenEhr.FhirConnect.Model;
using Ignixa.OpenEhr.FhirConnect.Reading;
using Ignixa.OpenEhr.FhirConnect.Writing;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// One FHIR → openEHR conversion: walks a context's start model over one admitted source (<see cref="FhirSource"/>),
/// stages the converted values in an <see cref="OpenEhrWritePlan"/> and builds and validates one composition. This part
/// checks the start model and builds; the other parts run mappings, conditions and values.
/// </summary>
/// <remarks>
/// <para>
/// The walk is sequential and deterministic: mappings run in model order and FHIR matches in source order; no time,
/// locale or identifier is invented. Every problem is a positioned, value-free issue of the source's diagnostics;
/// nothing throws except programmer errors and cancellation.
/// </para>
/// <para>One instance per conversion; not thread-safe. It keeps no state once the call returns.</para>
/// </remarks>
internal sealed partial class ToOpenEhrRun
{
    private readonly FhirSource _source;
    private readonly OperationalTemplate _template;
    private readonly OpenEhrWritePlan _plan;
    private readonly IDataTypeConverter _converter;
    private readonly ConversionOptions _options;
    private readonly int _maxDepth;
    private readonly CancellationToken _cancellationToken;

    /// <param name="maxDepth">The deepest nesting of mapping frames (<see cref="FhirConnectLoadOptions.MaxDepth"/> of the load, at most 64).</param>
    public ToOpenEhrRun(FhirSource source, OperationalTemplate template, IDataTypeConverter converter, ConversionOptions options, int maxDepth, CancellationToken cancellationToken)
    {
        _source = source;
        _template = template;
        _plan = new OpenEhrWritePlan(template, source.Diagnostics);
        _converter = converter;
        _options = options;
        _maxDepth = Math.Min(maxDepth, SourceLimits.MaxDepth);
        _cancellationToken = cancellationToken;
    }

    private SourceDiagnostics Diagnostics => _source.Diagnostics;

    /// <summary>Maps the source with the start model of <paramref name="context"/> and builds the composition.</summary>
    /// <returns>The validated composition, or null when an issue is fatal.</returns>
    /// <exception cref="OperationCanceledException">The conversion was cancelled.</exception>
    public Composition? Run(ResolvedContext context, ConstructionContext caller)
    {
        if (StartType(context.Start) is null)
        {
            return null;
        }

        return Diagnostics.HasFatal ? null : _plan.Build(caller, _cancellationToken);
    }

    /// <summary>
    /// The FHIR resource type the start model reads (the last segment of its <c>fhirConfig.structureDefinition</c>): a
    /// concrete R4 resource type, or <c>Bundle</c>. Without one nothing can be selected, which is fatal.
    /// </summary>
    private string? StartType(EffectiveModel model)
    {
        var type = model.Spec.FhirStructureDefinition is { } definition ? definition[(definition.LastIndexOf('/') + 1)..] : null;
        if (type is not null && R4Schema.IsConcreteResource(type))
        {
            return type;
        }

        ReportModel(FhirConnectIssueSeverity.Fatal, FhirConnectIssueCodes.UnsupportedConstruct, model, type is null
            ? "the start model has no fhirConfig.structureDefinition, so no source resource type is known"
            : "the start model's fhirConfig.structureDefinition is not a concrete FHIR R4 resource type, so no source resource can be selected");
        return null;
    }

    private void ReportModel(FhirConnectIssueSeverity severity, string code, EffectiveModel model, string message) =>
        Diagnostics.Add(severity, code, $"model '{model.Name}': {message}", null, Fidelity.Unmapped, new SourceReadOrigin(model.Name, model.Base.Location));
}
