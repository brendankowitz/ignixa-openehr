// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Sdt;
using Medino;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// Handles <see cref="UpdateFormattedCompositionCommand"/>: the body, decoded against the web template of the tenant's
/// template it names, is committed as <see cref="UpdateCompositionHandler"/> commits a canonical composition, with the
/// outcomes of the canonical update and of the body's read (see <see cref="CreateFormattedCompositionHandler"/>), and the
/// committed composition is answered in the requested representation (see <see cref="FormattedCompositionCommit"/>).
/// </summary>
public sealed class UpdateFormattedCompositionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships,
    IFlatFormat flat,
    IStructuredFormat structured,
    SdtFormatOptionsFactory sdtOptions)
    : IRequestHandler<UpdateFormattedCompositionCommand, OpenEhrResult<FormattedCompositionView>>
{
    private readonly FormattedCompositionCommit _commit = new(
        ehrs, versionedObjects, unitOfWork, systemIds, options, timeProvider, templates, codeMemberships, flat, structured, sdtOptions);

    public Task<OpenEhrResult<FormattedCompositionView>> HandleAsync(UpdateFormattedCompositionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.PrecedingVersionUid);

        // Captured before the first await: every attempt plans with the preceding version and the audit as the request gave them.
        VersionDescriptor version = VersionDescriptor.For(VersionOperation.Update, request.PrecedingVersionUid, request.Audit);
        return _commit.CommitAsync(
            request.TenantId,
            request.EhrId,
            request.Body,
            request.Output,
            create: false,
            content => VersionPlan.CompositionUpdate(request.VersionedObjectUid, version, content),
            cancellationToken);
    }
}
