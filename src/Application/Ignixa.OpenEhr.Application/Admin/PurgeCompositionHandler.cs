// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// Handles <see cref="PurgeCompositionCommand"/>, in the order <see cref="PurgeEhrHandler"/> does, with the versioned
/// object uid the first request error (a hyphenated UUID, <see cref="UuidText"/>). An EHR that does not exist is
/// <see cref="OpenEhrProblem.EhrNotFound"/>; an EHR without a COMPOSITION of that uid is <see cref="OpenEhrProblem.NotFound"/>.
/// </summary>
public sealed class PurgeCompositionHandler(IOpenEhrUnitOfWork unitOfWork, ISourceKeyDigester digester, PhysicalDeleteOptions options)
    : IRequestHandler<PurgeCompositionCommand, OpenEhrResult<PurgeView>>
{
    /// <summary>The request error of a versioned object uid that is not a hyphenated UUID.</summary>
    public const string InvalidUid = "versioned_object_uid is not a valid UUID.";

    private readonly IPhysicalDelete? _store = (unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork))) as IPhysicalDelete;
    private readonly ISourceKeyDigester _digester = digester ?? throw new ArgumentNullException(nameof(digester));
    private readonly PhysicalDeleteOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    public async Task<OpenEhrResult<PurgeView>> HandleAsync(PurgeCompositionCommand request, CancellationToken cancellationToken)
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
        if (!UuidText.TryParse(request.VersionedObjectUid, out Guid compositionUid))
        {
            errors.Add(InvalidUid);
        }

        PhysicalDelete.ValidateAudit(errors, request.ActorId, request.Reason);
        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        return await PhysicalDelete.PurgeAsync(
            _store,
            request.TenantId,
            PurgeTarget.Composition(request.EhrId, compositionUid),
            new PurgeAudit(request.ActorId, request.Reason),
            _options,
            cancellationToken);
    }
}
