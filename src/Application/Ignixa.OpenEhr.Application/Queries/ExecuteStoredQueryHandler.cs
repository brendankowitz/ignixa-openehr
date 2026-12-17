// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Handles <see cref="ExecuteStoredQuery"/>: resolves the stored query as <see cref="GetStoredQueryHandler"/> does (the
/// same <see cref="OpenEhrProblem.NotSupported"/>, <see cref="OpenEhrProblem.Invalid"/> and
/// <see cref="OpenEhrProblem.NotFound"/> outcomes) and delegates to the ad-hoc handler with the stored text, so every
/// check, the <see cref="AqlGuardrails"/> and the mapping of the executor's answer are the ad-hoc ones, and its problems
/// are returned unchanged. The result carries the stored query's qualified name (<see cref="AqlResultSet.Name"/>).
/// </summary>
/// <remarks>
/// The stored text is parsed again by the ad-hoc handler, which is what makes a query stored by an older server with a
/// grammar this one no longer accepts fail as an ad-hoc query would, rather than reach the executor unchecked.
/// </remarks>
public sealed class ExecuteStoredQueryHandler(
    ITemplateStore templates, IRequestHandler<ExecuteAqlQuery, OpenEhrResult<AqlResultSet>> adHoc)
    : IRequestHandler<ExecuteStoredQuery, OpenEhrResult<AqlResultSet>>
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly IRequestHandler<ExecuteAqlQuery, OpenEhrResult<AqlResultSet>> _adHoc =
        adHoc ?? throw new ArgumentNullException(nameof(adHoc));

    public async Task<OpenEhrResult<AqlResultSet>> HandleAsync(ExecuteStoredQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (StoredQueryRules.PortOf(_templates) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(StoredQueryRules.StoreNotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.QualifiedQueryName);
        ArgumentNullException.ThrowIfNull(request.QueryParameters);

        OpenEhrResult<QualifiedQueryName> name = StoredQueryRules.ParseName(request.QualifiedQueryName);
        if (!name.IsSuccess)
        {
            return name.Problem;
        }

        OpenEhrResult<QueryVersionPattern> version = StoredQueryRules.ParseVersion(request.Version);
        if (!version.IsSuccess)
        {
            return version.Problem;
        }

        StoredQueryRecord? record = await store.GetAsync(request.TenantId, name.Value, version.Value, cancellationToken);
        if (record is null)
        {
            return new OpenEhrProblem.NotFound(StoredQueryRules.NotFound);
        }

        OpenEhrResult<AqlResultSet> result = await _adHoc.HandleAsync(
            new ExecuteAqlQuery(request.TenantId, record.Q, request.QueryParameters, request.Offset, request.Fetch, request.EhrId),
            cancellationToken);
        return result.Map(resultSet => resultSet with { Name = record.Name.Value });
    }
}
