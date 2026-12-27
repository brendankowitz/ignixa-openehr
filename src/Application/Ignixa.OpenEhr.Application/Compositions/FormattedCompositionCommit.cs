// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Compositions;

/// <summary>
/// The commit of one composition from a simplified-format body, shared by the create and the update: the body is parsed
/// once, and every attempt of the <see cref="TemplateCheckedCommit"/> decodes it with the web template of the template
/// that attempt pinned, plans the composition (copy, uid checks, RM validation), has the template check validate it
/// against the same pinned template, lets the committer check the EHR and the preceding version, renders the requested
/// representation from the plan's copy with the uid the commit assigns, and only then submits. The tenant's system id
/// and one instant of the clock, the codecs' clock for every
/// attempt (not the commit's stamp), are read once for the command. A representation is answered only with a committed
/// version, so a conversion failure is never reported after a commit. When the store finds the template changed, the
/// retry decodes the original body again under the template as it is now: a body that now fails is refused as any body
/// is, and one that decodes to another composition (a different digest of its canonical JSON, taken before planning and
/// before the server's uid) is <see cref="OpenEhrProblem.AlreadyExists"/> with <see cref="SdtRefusals.ChangedMeaning"/>,
/// whether or not planning would accept it. The answer's warnings are the committed attempt's: its read's and its web
/// template's, counted once. Holds no state beyond
/// its dependencies.
/// </summary>
internal sealed class FormattedCompositionCommit(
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
{
    private readonly ISystemIdProvider _systemIds = systemIds ?? throw new ArgumentNullException(nameof(systemIds));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly IFlatFormat _flat = flat ?? throw new ArgumentNullException(nameof(flat));
    private readonly IStructuredFormat _structured = structured ?? throw new ArgumentNullException(nameof(structured));
    private readonly SdtFormatOptionsFactory _sdtOptions = sdtOptions ?? throw new ArgumentNullException(nameof(sdtOptions));
    private readonly ContributionCommitter _committer = new(ehrs, versionedObjects, unitOfWork, options, timeProvider);
    private readonly TemplateCheckedCommit _templateCheckedCommit = new(templates, codeMemberships, options);

    /// <summary>
    /// Commits the composition <paramref name="body"/> decodes, planned by <paramref name="plan"/> (a create when
    /// <paramref name="create"/>, otherwise an update of a composition) from the composition's bounded canonical JSON and
    /// the version <paramref name="precedingVersionUid"/> and <paramref name="audit"/> describe, to
    /// the EHR <paramref name="ehrId"/>, answering with the committed version in <paramref name="output"/>. A composition
    /// whose canonical JSON passes the payload's <see cref="SdtFormatOptions.MaxOutputBytes"/> is refused with
    /// <see cref="CanonicalSnapshot.TooLarge"/>. A create's root uid is the server's to assign, so the decoded one is dropped
    /// before the canonical JSON is taken: it neither counts towards the ceiling nor is part of the meaning a retry compares.
    /// Nested uids are content and stay; an update keeps its root uid for planning to check against the object it names.
    /// The audit is resolved (copied and validated) only once the body is parsed, and before the first await, so every
    /// attempt plans with the audit as the request gave it; its errors are the planning's.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public async Task<OpenEhrResult<FormattedCompositionView>> CommitAsync(
        TenantId tenantId,
        Guid ehrId,
        SdtBody body,
        CompositionOutput output,
        bool create,
        ObjectVersionId? precedingVersionUid,
        AuditInput audit,
        Func<CanonicalSnapshot, VersionDescriptor, OpenEhrResult<VersionPlan>> plan,
        CancellationToken cancellationToken)
    {
        TenantId.ThrowIfDefault(tenantId);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(plan);
        cancellationToken.ThrowIfCancellationRequested();

        // Before the id is hashed or looked up, or the body is parsed: the Api bounds the id, but Application does not rely on it.
        if (TemplateIdBound.IsTooLong(body.TemplateId, options.TemplateIdMaxUtf8Bytes))
        {
            return new OpenEhrProblem.Invalid([TemplateIdBound.TooLong]);
        }

        string systemId = _systemIds.GetSystemId(tenantId);
        SdtFormatOptions codecOptions = _sdtOptions.Create(_timeProvider.GetUtcNow(), payloadCount: 1);
        OpenEhrResult<ParsedSdtBody> parsed = ParsedSdtBody.Parse(body);

        // Owned before the check, so a canceled request still disposes it; then neither the body's refusal nor its
        // commit is answered to a canceled request.
        using ParsedSdtBody? input = parsed.IsSuccess ? parsed.Value : null;
        cancellationToken.ThrowIfCancellationRequested();
        if (input is null)
        {
            return parsed.Problem;
        }

        VersionDescriptor version = VersionDescriptor.For(create ? VersionOperation.Create : VersionOperation.Update, precedingVersionUid, audit);
        // The current attempt's work, replaced by each attempt: a retry discards the plans, the web template, the
        // rendered document and the warnings of the attempt the store refused.
        SdtAttempt? attempt = null;
        WebTemplate? webTemplate = null;
        CompositionDocument? document = null;
        var meanings = new SdtMeanings(payloads: 1);
        OpenEhrResult<CommittedContribution> committed = await _templateCheckedCommit.CommitAsync(
            tenantId,
            systemId,
            async pins =>
            {
                (attempt, webTemplate, document) = (null, null, null);
                var current = new SdtAttempt(pins, _flat, _structured, codecOptions, _sdtOptions);

                // The decoded composition's canonical JSON, written once under the payload's output ceiling: planning reads
                // its copy from it and its digest is the composition's meaning, so the graph is serialized only this once
                // and never past the ceiling.
                OpenEhrResult<(CanonicalSnapshot Content, WebTemplate WebTemplate)> decoded =
                    await current.DecodeContentAsync(input, create, cancellationToken);
                if (!decoded.IsSuccess)
                {
                    return decoded.Problem;
                }

                // A retry decodes the same body with the template as it is now; a body that now decodes to another
                // composition is refused rather than committed with a meaning its client did not send. The meaning is
                // compared before planning, which could refuse the other composition for a reason of its own.
                if (meanings.Compare(0, decoded.Value.Content, cancellationToken) is { } changed)
                {
                    return changed;
                }

                OpenEhrResult<VersionPlan> planned = plan(decoded.Value.Content, version);
                if (!planned.IsSuccess)
                {
                    return planned.Problem;
                }

                (attempt, webTemplate) = (current, decoded.Value.WebTemplate);
                return new OpenEhrResult<IReadOnlyList<VersionPlan>>([planned.Value]);
            },
            label: null,
            beforeCommit: null,
            (plans, revisions) => _committer.AttemptAsync(
                tenantId,
                systemId,
                ehrId,
                null,
                plans[0].Audit.Audit,
                plans,
                revisions,
                beforeSubmit: () =>
                {
                    // Rendered once the committer has found the EHR and the preceding version as the plan needs them, so a
                    // missing EHR or a stale version is answered as such; and from the plan's copy with the uid the
                    // commit assigns, so the representation is of the composition as it will be stored.
                    if (output is CompositionOutput.None)
                    {
                        return null;
                    }

                    OpenEhrResult<CompositionDocument> rendered = attempt!.Render((Composition)plans[0].Data!, webTemplate!, output, cancellationToken);
                    if (!rendered.IsSuccess)
                    {
                        return rendered.Problem;
                    }

                    document = rendered.Value;
                    return null;
                },
                label: null,
                contentLabel: null,
                cancellationToken),
            afterRefusedCommit: null,
            cancellationToken);
        return committed.Map(c => new FormattedCompositionView(VersionView.From(c.Writes[0], c.Record.Uid), document, attempt!.Warnings));
    }
}
