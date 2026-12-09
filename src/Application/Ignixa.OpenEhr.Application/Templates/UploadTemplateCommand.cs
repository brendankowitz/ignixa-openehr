// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>Provisions an operational template (OPT 1.4 XML) in the tenant (<c>POST /definition/template/adl1.4</c>).</summary>
public sealed record UploadTemplateCommand(TenantId TenantId, string OptXml) : IRequest<OpenEhrResult<TemplateView>>;
