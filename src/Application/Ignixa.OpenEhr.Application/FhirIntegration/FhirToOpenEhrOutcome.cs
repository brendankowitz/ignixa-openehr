// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.FhirConnect;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// The outcome of <see cref="IFhirToOpenEhrTransformer.TransformAsync"/>: the engine's result, or why the engine was not
/// run. The hierarchy is closed: only the nested records derive from it.
/// </summary>
public abstract record FhirToOpenEhrOutcome
{
    private FhirToOpenEhrOutcome()
    {
    }

    /// <summary>The engine ran.</summary>
    /// <param name="Result">
    /// The engine's result, issues and fidelity included, with what it established about the source (ruling 1):
    /// <see cref="FhirConnectResult{T}.SourceAdmitted"/>, <see cref="FhirConnectResult{T}.SourceRoot"/> and
    /// <see cref="FhirConnectResult{T}.Subject"/>. Its value may be null or metadata only, so admission is never inferred from it.
    /// </param>
    public sealed record Transformed(FhirConnectResult<Composition> Result) : FhirToOpenEhrOutcome;

    /// <summary>The tenant has no FHIR Connect engine (see <see cref="FhirConnectEngineRegistry"/>).</summary>
    public sealed record NotConfigured : FhirToOpenEhrOutcome;

    /// <summary>The template id is not one the tenant's engine maps to (<see cref="FhirConnectTenantEngine.TemplateIds"/>).</summary>
    public sealed record UnknownTemplate : FhirToOpenEhrOutcome;
}
