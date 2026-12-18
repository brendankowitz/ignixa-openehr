// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Medino;

namespace Ignixa.OpenEhr.Application.Tags;

/// <summary>
/// Handles <see cref="GetItemTagsQuery"/>. A store without the item tag port answers
/// <see cref="OpenEhrProblem.NotSupported"/> first, before anything is read. A <c>uid_based_id</c> that is neither a version
/// uid nor a versioned object uid is <see cref="OpenEhrProblem.Invalid"/>; an unknown EHR is
/// <see cref="OpenEhrProblem.EhrNotFound"/>, and then a target the EHR does not have (also one of the other kind, or a uid
/// this server can never store) is <see cref="OpenEhrProblem.NotFound"/>. The texts are fixed and quote no uid.
/// </summary>
public sealed class GetItemTagsHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetItemTagsQuery, OpenEhrResult<IReadOnlyList<ItemTagView>>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));

    public async Task<OpenEhrResult<IReadOnlyList<ItemTagView>>> HandleAsync(GetItemTagsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ItemTagRules.PortOf(_versionedObjects) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(ItemTagRules.StoreNotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.UidBasedId);
        ItemTagRules.ThrowIfNotTaggable(request.Kind);

        OpenEhrResult<UidBasedTarget> uid = UidBasedTarget.Parse(request.UidBasedId);
        if (!uid.IsSuccess)
        {
            return uid.Problem;
        }

        OpenEhrResult<IReadOnlyList<ItemTagRecord>> records = await ItemTagRules.RunAsync(
            _ehrs,
            request.TenantId,
            request.EhrId,
            request.Kind,
            ItemTagRules.TargetOf(request.Kind, uid.Value),
            target => store.ListAsync(request.TenantId, request.EhrId, target, cancellationToken),
            cancellationToken);
        return records.Map(ItemTagRules.Views);
    }
}
