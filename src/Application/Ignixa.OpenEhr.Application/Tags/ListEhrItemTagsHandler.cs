// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Medino;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// Handles <see cref="ListEhrItemTagsQuery"/>. A store without the item tag port answers
/// <see cref="OpenEhrProblem.NotSupported"/> first, before anything is read; an unknown EHR is
/// <see cref="OpenEhrProblem.EhrNotFound"/>. An empty filter is the same as an absent one, and no filter value is
/// refused: a text no tag has selects nothing.
/// </summary>
public sealed class ListEhrItemTagsHandler(IVersionedObjectStore versionedObjects)
    : IRequestHandler<ListEhrItemTagsQuery, OpenEhrResult<IReadOnlyList<ItemTagView>>>
{
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));

    public async Task<OpenEhrResult<IReadOnlyList<ItemTagView>>> HandleAsync(ListEhrItemTagsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ItemTagRules.PortOf(_versionedObjects) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(ItemTagRules.StoreNotSupported);
        }

        var filter = new ItemTagFilter(
            ItemTagRules.NullIfEmpty(request.Key),
            ItemTagRules.NullIfEmpty(request.Value),
            ItemTagRules.NullIfEmpty(request.TargetPath));
        return await store.ListByEhrAsync(request.TenantId, request.EhrId, filter, cancellationToken) switch
        {
            ItemTagResult.TagList found => new OpenEhrResult<IReadOnlyList<ItemTagView>>(ItemTagRules.Views(found.Records)),
            ItemTagResult.EhrNotFound => new OpenEhrProblem.EhrNotFound(request.EhrId),
            var other => throw new InvalidOperationException($"Unexpected item tag result {other.GetType().Name} for a list by EHR."),
        };
    }
}
