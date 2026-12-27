// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>
/// Gets the example composition of a template of the tenant (ITS-REST 1.1.0
/// <c>GET /definition/template/adl1.4/{template_id}/example</c>), rendered in <paramref name="Output"/>.
/// </summary>
/// <remarks>
/// Only <c>type=input</c> at <c>detail_level=required</c> is generated: <paramref name="Type"/> and
/// <paramref name="DetailLevel"/> default to those when null, and any other value or combination is
/// <see cref="OpenEhrProblem.Invalid"/> (400, the error the specification permits), never a fallback. The query mutates
/// nothing, so the Api answers it with <c>Cache-Control: no-store</c>: every request generates the example afresh.
/// </remarks>
/// <param name="TenantId">The tenant whose template it is.</param>
/// <param name="TemplateId">The template id, compared ordinally.</param>
/// <param name="Type">The <c>type</c> query parameter as sent, or null when absent.</param>
/// <param name="DetailLevel">The <c>detail_level</c> query parameter as sent, or null when absent.</param>
/// <param name="Output">The negotiated representation: canonical JSON or XML, FLAT or STRUCTURED (never none).</param>
public sealed record GetTemplateExampleQuery(TenantId TenantId, string TemplateId, string? Type, string? DetailLevel, CompositionOutput Output)
    : IRequest<OpenEhrResult<TemplateExampleDocument>>;
