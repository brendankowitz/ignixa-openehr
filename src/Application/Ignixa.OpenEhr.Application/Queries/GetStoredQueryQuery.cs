// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Gets one stored query: ITS-REST <c>GET /definition/query/{name}/{version}</c>. <paramref name="Version"/> is a whole
/// version, or a prefix (<c>M</c> or <c>M.m</c>) that selects the latest version with that prefix; null or empty selects
/// the latest version of the name.
/// </summary>
public sealed record GetStoredQueryQuery(TenantId TenantId, string QualifiedQueryName, string? Version)
    : IRequest<OpenEhrResult<StoredQueryView>>;
