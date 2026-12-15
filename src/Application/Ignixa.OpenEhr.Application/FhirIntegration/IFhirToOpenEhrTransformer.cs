// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Paths;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Converts a submitted FHIR source to a COMPOSITION with the tenant's FHIR Connect engine (ruling 1). The seam between
/// the FHIR operation handlers and the engine. The engine alone reports what it admitted of the source (a result's
/// source summary is settable only by the engine), so a fake can stand in only for a source that was not admitted.
/// </summary>
public interface IFhirToOpenEhrTransformer
{
    /// <summary>Converts <paramref name="utf8Json"/>, the raw request body, into a COMPOSITION of <paramref name="templateId"/>.</summary>
    /// <param name="tenantId">The tenant whose engine converts.</param>
    /// <param name="utf8Json">The raw UTF-8 JSON as received; never parsed outside the engine. Keep it unchanged until the call completes.</param>
    /// <param name="fhirVersion">The FHIR release the caller asserted, passed to the engine unchanged (ruling 3).</param>
    /// <param name="templateId">The template to convert to (ordinal).</param>
    /// <param name="context">The COMPOSITION metadata; its template id must equal <paramref name="templateId"/>.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>
    /// <see cref="FhirToOpenEhrOutcome.NotConfigured"/> when the tenant has no engine,
    /// <see cref="FhirToOpenEhrOutcome.UnknownTemplate"/> when its engine maps to no template with the id (the engine is
    /// then not run), otherwise <see cref="FhirToOpenEhrOutcome.Transformed"/>.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    Task<FhirToOpenEhrOutcome> TransformAsync(
        TenantId tenantId,
        ReadOnlyMemory<byte> utf8Json,
        FhirVersion? fhirVersion,
        string templateId,
        ConstructionContext context,
        CancellationToken cancellationToken);
}
