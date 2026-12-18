// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Handles <see cref="GetStoredQueryQuery"/>. A store without the stored query port answers
/// <see cref="OpenEhrProblem.NotSupported"/> before the input is read; an invalid name or version is
/// <see cref="OpenEhrProblem.Invalid"/>; and no stored query with that name and a matching version (in this tenant) is
/// <see cref="OpenEhrProblem.NotFound"/>, whose sentence does not repeat the name.
/// </summary>
public sealed class GetStoredQueryHandler(ITemplateStore templates)
    : IRequestHandler<GetStoredQueryQuery, OpenEhrResult<StoredQueryView>>
{
    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));

    public async Task<OpenEhrResult<StoredQueryView>> HandleAsync(GetStoredQueryQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (StoredQueryRules.PortOf(_templates) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(StoredQueryRules.StoreNotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.QualifiedQueryName);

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
        return record is null
            ? new OpenEhrProblem.NotFound(StoredQueryRules.NotFound)
            : StoredQueryView.From(record);
    }
}
