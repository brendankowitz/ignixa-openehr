// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Stores an AQL query under a qualified name and version: ITS-REST <c>PUT /definition/query/{name}[/{version}]</c>.
/// <paramref name="QualifiedQueryName"/> is <c>[{namespace}::]{query-name}</c>; <paramref name="Version"/> is a whole
/// version (<c>M.m.p</c>, stored as given), a prefix (<c>M</c> or <c>M.m</c>) or none, in which case the server assigns
/// the next version; <paramref name="QueryType"/> is <c>AQL</c> (any case) or null for <c>AQL</c>;
/// <paramref name="Q"/> is the query text.
/// </summary>
public sealed record StoreQueryCommand(
    TenantId TenantId,
    string QualifiedQueryName,
    string? Version,
    string? QueryType,
    string Q) : IRequest<OpenEhrResult<StoredQueryView>>;
