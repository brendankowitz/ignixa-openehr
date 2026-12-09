// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>Lists the tenant's templates ordered by template id, ordinally (<c>GET /definition/template/adl1.4</c>).</summary>
public sealed record ListTemplatesQuery(TenantId TenantId) : IRequest<OpenEhrResult<IReadOnlyList<TemplateView>>>;
