// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Executes an ad-hoc AQL query: ITS-REST <c>GET /query/aql</c> and <c>POST /query/aql</c>. <paramref name="Q"/> is the
/// query text (<c>q</c>), <paramref name="QueryParameters"/> the values bound to its <c>$</c> parameters
/// (<c>query_parameters</c>), <paramref name="Offset"/> and <paramref name="Fetch"/> the REST paging (<c>offset</c>,
/// <c>fetch</c>), which slices the rows the query's own <c>LIMIT</c>/<c>OFFSET</c> select, and <paramref name="EhrId"/>
/// (<c>ehr_id</c>) scopes a query whose FROM starts with an EHR to that EHR.
/// </summary>
public sealed record ExecuteAqlQuery(
    TenantId TenantId,
    string Q,
    IReadOnlyDictionary<string, object?> QueryParameters,
    int? Offset,
    int? Fetch,
    Guid? EhrId) : IRequest<OpenEhrResult<AqlResultSet>>;
