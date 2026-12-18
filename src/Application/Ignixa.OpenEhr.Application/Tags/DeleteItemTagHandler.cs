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
/// Handles <see cref="DeleteItemTagCommand"/>. The refusals come in this order: a store without the item tag port is
/// <see cref="OpenEhrProblem.NotSupported"/>, before anything is read; a bad <c>uid_based_id</c> is
/// <see cref="OpenEhrProblem.Invalid"/>; an unknown EHR is <see cref="OpenEhrProblem.EhrNotFound"/>; a target the EHR does
/// not have is <see cref="OpenEhrProblem.NotFound"/>; and a target with no tag of that key is
/// <see cref="OpenEhrProblem.NotFound"/> with its own fixed sentence. Success states how many tags went.
/// </summary>
public sealed class DeleteItemTagHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<DeleteItemTagCommand, OpenEhrResult<ItemTagsDeleted>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));

    public async Task<OpenEhrResult<ItemTagsDeleted>> HandleAsync(DeleteItemTagCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ItemTagRules.PortOf(_versionedObjects) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(ItemTagRules.StoreNotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.UidBasedId);
        ArgumentNullException.ThrowIfNull(request.Key);
        ItemTagRules.ThrowIfNotTaggable(request.Kind);

        OpenEhrResult<UidBasedTarget> uid = UidBasedTarget.Parse(request.UidBasedId);
        if (!uid.IsSuccess)
        {
            return uid.Problem;
        }

        OpenEhrResult<IReadOnlyList<ItemTagRecord>> removed = await ItemTagRules.RunAsync(
            _ehrs,
            request.TenantId,
            request.EhrId,
            request.Kind,
            ItemTagRules.TargetOf(request.Kind, uid.Value),
            target => store.DeleteAsync(request.TenantId, request.EhrId, target, request.Key, cancellationToken),
            cancellationToken);
        return removed.Map(records => new ItemTagsDeleted(records.Count));
    }
}
