// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Gets the web template (<c>application/openehr.wt+json</c>) of a template of the tenant.
/// </summary>
public sealed record GetWebTemplateQuery(TenantId TenantId, string TemplateId) : IRequest<OpenEhrResult<WebTemplateDocument>>;
