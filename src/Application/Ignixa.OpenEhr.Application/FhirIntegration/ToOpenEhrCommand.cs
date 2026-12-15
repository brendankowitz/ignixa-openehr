// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.Abstractions;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Converts a FHIR resource or Bundle to a COMPOSITION with the tenant's FHIR Connect mappings, without storing anything
/// (<c>$toopenehr</c>; see <see cref="ToOpenEhrHandler"/>).
/// </summary>
/// <param name="TenantId">The tenant whose mappings convert.</param>
/// <param name="Body">The request body as received: raw UTF-8 JSON, parsed only by the engine within its bounds.</param>
/// <param name="FhirVersion">The FHIR release the Api asserted for the body (ruling 3), passed to the engine unchanged.</param>
/// <param name="TemplateId">The required <c>templateId</c> parameter: the template to convert to (ruling 2).</param>
public sealed record ToOpenEhrCommand(TenantId TenantId, ReadOnlyMemory<byte> Body, FhirVersion? FhirVersion, string TemplateId)
    : IRequest<OpenEhrResult<ToOpenEhrView>>;
