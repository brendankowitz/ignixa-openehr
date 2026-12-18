// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Replaces the tenant's template <paramref name="TemplateId"/> by <paramref name="OptXml"/> (OPT 1.4 XML, already decoded,
/// stored exactly as given) while no stored composition uses it and the tenant's FHIR Connect bootstrap does not depend on
/// it: an administrative request (the Api's route is a later task). The OPT must name the same template id. Answers the new template's metadata.
/// </summary>
public sealed record ReplaceTemplateCommand(TenantId TenantId, string TemplateId, string OptXml) : IRequest<OpenEhrResult<TemplateView>>;
