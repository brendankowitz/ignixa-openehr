// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Executes a stored query: ITS-REST <c>GET</c> and <c>POST /query/{name}[/{version}]</c>. It resolves the stored text as
/// <see cref="GetStoredQueryQuery"/> does (<paramref name="Version"/> null or empty is the latest version) and then runs
/// it as <see cref="ExecuteAqlQuery"/> with the remaining arguments, which mean the same here:
/// <paramref name="QueryParameters"/>, <paramref name="Offset"/>, <paramref name="Fetch"/> and <paramref name="EhrId"/>.
/// </summary>
public sealed record ExecuteStoredQuery(
    TenantId TenantId,
    string QualifiedQueryName,
    string? Version,
    IReadOnlyDictionary<string, object?> QueryParameters,
    int? Offset,
    int? Fetch,
    Guid? EhrId) : IRequest<OpenEhrResult<AqlResultSet>>;
