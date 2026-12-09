// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Medino;

namespace Ignixa.OpenEhr.Application.Ehrs;

/// <summary>
/// Handles <see cref="GetEhrBySubjectQuery"/>. The subject link and the EHR_STATUS are read separately, so a status
/// update in between can move the subject away; the EHR is returned only when the status read names the subject.
/// </summary>
public sealed class GetEhrBySubjectHandler(ISubjectLinkStore subjectLinks, IEhrStore ehrs, IVersionedObjectStore versionedObjects)
    : IRequestHandler<GetEhrBySubjectQuery, OpenEhrResult<EhrView>>
{
    private readonly ISubjectLinkStore _subjectLinks = subjectLinks ?? throw new ArgumentNullException(nameof(subjectLinks));
    private readonly VersionedObjectReader _reader = new(ehrs, versionedObjects);

    public async Task<OpenEhrResult<EhrView>> HandleAsync(GetEhrBySubjectQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Subject);
        // The subject identifies a patient, so the message does not name it.
        var notFound = new OpenEhrProblem.NotFound("No EHR has the given subject.");
        Guid? ehrId = await _subjectLinks.FindEhrIdAsync(request.TenantId, request.Subject, cancellationToken);
        if (ehrId is null)
        {
            return notFound;
        }

        OpenEhrResult<EhrRecord> ehr = await _reader.GetEhrAsync(request.TenantId, ehrId.Value, cancellationToken);
        if (!ehr.IsSuccess)
        {
            return ehr.Problem;
        }

        EhrView view = await _reader.GetEhrViewAsync(request.TenantId, ehr.Value, cancellationToken);
        return request.Subject.Equals(EhrStatusRules.SubjectOf((EhrStatus)view.EhrStatus.Data!)) ? view : notFound;
    }
}