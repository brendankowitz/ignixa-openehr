// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Lists every version of the tenant's stored queries whose name matches <paramref name="NamePattern"/>: ITS-REST
/// <c>GET /definition/query/{name pattern}</c>. Null or empty lists all; a pattern containing <c>::</c> names one query
/// (<c>org.openehr::compositions</c> lists all its versions); any other pattern lists the queries whose qualified name
/// starts with it (<c>org.openehr</c>). Ordered by name (ordinal), then version ascending.
/// </summary>
public sealed record ListStoredQueriesQuery(TenantId TenantId, string? NamePattern)
    : IRequest<OpenEhrResult<IReadOnlyList<StoredQueryView>>>;
