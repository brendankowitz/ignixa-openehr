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
/// Handles <see cref="CreateFormattedCompositionCommand"/>: the body, decoded against the web template of the tenant's
/// template it names, is committed as <see cref="CreateCompositionHandler"/> commits a canonical composition, and the
/// committed composition is answered in the requested representation (see <see cref="FormattedCompositionCommit"/>).
/// Besides the canonical create's outcomes: a body that is not one well-formed JSON value within the size and depth
/// limits, or that the format refuses as malformed (key syntax, shape, a duplicate field, an unknown root, key, context
/// field or suffix), is <see cref="OpenEhrProblem.Invalid"/>; a template id the tenant does not have, a template with no
/// web template, and every other refusal of the read are <see cref="OpenEhrProblem.Unprocessable"/>; a representation
/// that cannot be produced is <see cref="OpenEhrProblem.NotAcceptable"/>, and nothing is committed. Each error is a fixed
/// sentence with an allowlisted code (see <see cref="SdtRefusals"/>).
/// </summary>
public sealed class CreateFormattedCompositionHandler(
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
    : IRequestHandler<CreateFormattedCompositionCommand, OpenEhrResult<FormattedCompositionView>>
{
    private readonly FormattedCompositionCommit _commit = new(
        ehrs, versionedObjects, unitOfWork, systemIds, options, timeProvider, templates, codeMemberships, flat, structured, sdtOptions);

    public Task<OpenEhrResult<FormattedCompositionView>> HandleAsync(CreateFormattedCompositionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Captured before the first await: every attempt plans with the audit as the request gave it.
        VersionDescriptor version = VersionDescriptor.For(VersionOperation.Create, null, request.Audit);
        return _commit.CommitAsync(
            request.TenantId,
            request.EhrId,
            request.Body,
            request.Output,
            create: true,
            content => VersionPlan.NewComposition(content, version),
            cancellationToken);
    }
}
