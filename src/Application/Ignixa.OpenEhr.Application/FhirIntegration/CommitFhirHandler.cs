// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.FhirIntegration;

/// <summary>
/// Handles <see cref="CommitFhirCommand"/> (<c>$commit</c>, rulings 4, 5, 6 and 10): converts the source as
/// <c>$toopenehr</c> does, then commits the COMPOSITION to the EHR of the source's Patient through the same planning,
/// template gate and committer as the composition routes. The admission, subject, receipt, association, concurrency and
/// storage rules are <see cref="FhirSourceCommitter"/>'s, which the FHIR sync job shares.
/// </summary>
public sealed class CommitFhirHandler(
    FhirIntegrationSettings settings,
    IFhirToOpenEhrTransformer transformer,
    TimeProvider timeProvider,
    ISubjectLinkStore subjectLinks,
    IIngestionStore ingestion,
    IContributionStore contributions,
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships)
    : IRequestHandler<CommitFhirCommand, OpenEhrResult<CommitFhirView>>
{
    /// <summary>The most times one command plans and submits its commit.</summary>
    public const int MaxAttempts = FhirSourceCommitter.MaxAttempts;

    private readonly FhirSourceCommitter _committer = new(
        settings,
        transformer,
        timeProvider,
        subjectLinks,
        ingestion,
        contributions,
        ehrs,
        versionedObjects,
        unitOfWork,
        systemIds,
        options,
        templates,
        codeMemberships);

    public Task<OpenEhrResult<CommitFhirView>> HandleAsync(CommitFhirCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _committer.CommitAsync(request.TenantId, request.Body, request.FhirVersion, request.TemplateId, cancellationToken);
    }
}