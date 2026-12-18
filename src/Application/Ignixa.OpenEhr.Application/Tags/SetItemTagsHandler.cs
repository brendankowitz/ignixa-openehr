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
/// Handles <see cref="SetItemTagsCommand"/>. The refusals come in this order, the first that applies being the answer: a
/// store without the item tag port is <see cref="OpenEhrProblem.NotSupported"/>, before anything is read; a bad
/// <c>uid_based_id</c>, then a bad body, are <see cref="OpenEhrProblem.Invalid"/> (the body's errors all listed, each
/// prefixed <c>tags[i]: </c>, none quoting a submitted value: a missing or empty key, a key with leading or trailing
/// whitespace, an empty value, control characters, a key, value or target path over its bound, a target path that is not an
/// archetype path, two tags with one key and target path, more than <see cref="Domain.IItemTagStore.MaxTagsPerTarget"/> tags);
/// then an unknown EHR is <see cref="OpenEhrProblem.EhrNotFound"/>, and a target the EHR does not have is
/// <see cref="OpenEhrProblem.NotFound"/>. A target path of <c>""</c> means the whole target and is stored as none.
/// </summary>
public sealed class SetItemTagsHandler(IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<SetItemTagsCommand, OpenEhrResult<IReadOnlyList<ItemTagView>>>
{
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly IVersionedObjectStore _versionedObjects = versionedObjects ?? throw new ArgumentNullException(nameof(versionedObjects));

    public async Task<OpenEhrResult<IReadOnlyList<ItemTagView>>> HandleAsync(SetItemTagsCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (ItemTagRules.PortOf(_versionedObjects) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(ItemTagRules.StoreNotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.UidBasedId);
        ArgumentNullException.ThrowIfNull(request.Tags);
        ItemTagRules.ThrowIfNotTaggable(request.Kind);

        OpenEhrResult<UidBasedTarget> uid = UidBasedTarget.Parse(request.UidBasedId);
        if (!uid.IsSuccess)
        {
            return uid.Problem;
        }

        OpenEhrResult<IReadOnlyList<ItemTag>> tags = ItemTagRules.ReadTags(request.Tags);
        if (!tags.IsSuccess)
        {
            return tags.Problem;
        }

        OpenEhrResult<IReadOnlyList<ItemTagRecord>> records = await ItemTagRules.RunAsync(
            _ehrs,
            request.TenantId,
            request.EhrId,
            request.Kind,
            ItemTagRules.TargetOf(request.Kind, uid.Value),
            target => store.ReplaceAsync(request.TenantId, request.EhrId, target, tags.Value, cancellationToken),
            cancellationToken);
        return records.Map(ItemTagRules.Views);
    }
}
