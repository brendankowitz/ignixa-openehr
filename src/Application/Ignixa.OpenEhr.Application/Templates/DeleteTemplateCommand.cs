// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Deletes the tenant's template <paramref name="TemplateId"/> while no stored composition uses it and the tenant's FHIR
/// Connect bootstrap does not depend on it: an administrative request (the Api's route is a later task). Answers the deleted template's metadata.
/// </summary>
public sealed record DeleteTemplateCommand(TenantId TenantId, string TemplateId) : IRequest<OpenEhrResult<TemplateView>>;
