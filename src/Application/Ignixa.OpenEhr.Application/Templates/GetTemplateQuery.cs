// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>Gets a template with its OPT XML (<c>GET /definition/template/adl1.4/{template_id}</c>).</summary>
public sealed record GetTemplateQuery(TenantId TenantId, string TemplateId) : IRequest<OpenEhrResult<TemplateDocument>>;
