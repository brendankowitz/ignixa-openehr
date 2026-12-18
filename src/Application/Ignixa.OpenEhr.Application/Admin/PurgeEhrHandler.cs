// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// Handles <see cref="PurgeEhrCommand"/>. The answers come in this order, the first that applies being the answer: a unit
/// of work that is not an <see cref="IPhysicalDelete"/>, then a tenant without a purge key, both
/// <see cref="OpenEhrProblem.NotSupported"/> before the request is looked at or anything is read; then the request
/// (<see cref="OpenEhrProblem.Invalid"/>: the actor, then the reason); then the store's purge, as
/// <see cref="PhysicalDelete.PurgeAsync"/> maps it.
/// </summary>
public sealed class PurgeEhrHandler(IOpenEhrUnitOfWork unitOfWork, ISourceKeyDigester digester, PhysicalDeleteOptions options)
    : IRequestHandler<PurgeEhrCommand, OpenEhrResult<PurgeView>>
{
    private readonly IPhysicalDelete? _store = (unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork))) as IPhysicalDelete;
    private readonly ISourceKeyDigester _digester = digester ?? throw new ArgumentNullException(nameof(digester));
    private readonly PhysicalDeleteOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    public async Task<OpenEhrResult<PurgeView>> HandleAsync(PurgeEhrCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_store is null)
        {
            return new OpenEhrProblem.NotSupported(PhysicalDelete.NoCapability);
        }

        if (_digester.CurrentKeyId(request.TenantId) is null)
        {
            return new OpenEhrProblem.NotSupported(PhysicalDelete.NoPurgeKey);
        }

        List<string> errors = [];
        PhysicalDelete.ValidateAudit(errors, request.ActorId, request.Reason);
        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        return await PhysicalDelete.PurgeAsync(
            _store,
            request.TenantId,
            PurgeTarget.Ehr(request.EhrId),
            new PurgeAudit(request.ActorId, request.Reason),
            _options,
            cancellationToken);
    }
}
