// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Collections.Immutable;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Handles <see cref="CommitSdtContributionCommand"/> with the canonical contribution's machinery
/// (<see cref="CommitContributionHandler"/>: the envelope checks, the planning with the duplicate-object check, the
/// template check, the contribution uid's replay precedence, the committer's checks and the store's atomic commit), in
/// phases, the first that fails deciding the answer:
/// <list type="number">
/// <item>Before any body is parsed: no versions; a template id longer than
/// <see cref="OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes"/> UTF-8 bytes, the request's alone or else each
/// version's data's, listed together (<see cref="TemplateIdBound.TooLong"/>), before any id is compared with another; the contribution uid and audit; for each version, a missing version,
/// data of another template or shape than the request's (<see cref="OtherTemplateOrShape"/>), a deletion with data
/// (<see cref="DeletionWithData"/>) and a creation or update without data (<see cref="DataRequired"/>), all
/// <see cref="OpenEhrProblem.Invalid"/> listed together; then more than 64 MiB of data in all
/// (<see cref="TooMuchData"/>), and more payloads than one attempt can share its budget between
/// (<see cref="TooManyPayloads"/>), each Invalid alone. Admission reads only each version's body, which owns its bytes, and
/// the operation its change type names.</item>
/// <item>Each payload is parsed once, in order (<see cref="ParsedSdtBody"/>), and kept through every attempt; the first
/// that is not well-formed JSON is Invalid. Only then, still before the first await and checking cancellation between
/// versions, is each version captured as every attempt reads it: its preceding version uid and its audit as resolved,
/// copied and validated (see <see cref="VersionDescriptor"/>), whose errors are its planning's. No attempt reads the
/// caller's list or objects, which it may change while an attempt is in flight.</item>
/// <item>Each attempt decodes the payloads one after another, checking cancellation between them, with the web template of
/// the template it pinned and options whose clock is one read of the injected clock for the command and whose limits are
/// each payload's share of the attempt's budget (<see cref="SdtFormatOptionsFactory"/>, <c>N</c> the number of payloads);
/// takes each composition's canonical JSON under its share of the output budget, a create's root uid dropped; and on a
/// retry refuses a payload that now decodes to another composition with <see cref="SdtRefusals.ChangedMeaning"/> (409).
/// The first payload refused is the answer, its errors labelled with its <c>versions[i]</c>: the read's refusals as
/// <see cref="SdtRefusals"/> maps them, Invalid or <see cref="OpenEhrProblem.Unprocessable"/>.</item>
/// <item>The versions are planned from those canonical JSONs (and the deletions without data) and committed as the
/// canonical contribution commits its versions, all or nothing; a request error the committer finds for one version (its
/// target already deleted, for example) is labelled with its <c>versions[i]</c> too, which the canonical contribution's
/// is not.</item>
/// </list>
/// The answer is the committed contribution, reference-only as the canonical contribution's (no codec runs on it), with the
/// warnings of the committed attempt's reads, and of the web template they were read with (once, not per payload), counted
/// by code. Every error is a fixed sentence: none quotes the data, the
/// template id or a codec's text. The contribution is read back with <see cref="GetContributionQuery"/>, unchanged.
/// </summary>
public sealed class CommitSdtContributionHandler(
    IEhrStore ehrs,
    IVersionedObjectStore versionedObjects,
    IContributionStore contributions,
    IOpenEhrUnitOfWork unitOfWork,
    ISystemIdProvider systemIds,
    OpenEhrApplicationOptions options,
    TimeProvider timeProvider,
    TemplateCatalog templates,
    ITenantCodeMembershipRegistry codeMemberships,
    IFlatFormat flat,
    IStructuredFormat structured,
    SdtFormatOptionsFactory sdtOptions)
    : IRequestHandler<CommitSdtContributionCommand, OpenEhrResult<SdtContributionView>>
{
    /// <summary>The request error, after its version's label, of a deletion that carries data.</summary>
    internal const string DeletionWithData = VersionPlan.DeletionWithData;

    /// <summary>The request error, after its version's label, of a creation or update without data.</summary>
    internal const string DataRequired = VersionPlan.DataRequired;

    /// <summary>The request error, after its version's label, of data whose template id or shape is not the request's.</summary>
    internal const string OtherTemplateOrShape = "The data is not in the template and the format the request names.";

    /// <summary>The request error of a contribution whose data is larger in all than <see cref="ParsedSdtBody.MaxBytes"/>.</summary>
    internal const string TooMuchData = "The contribution's simplified-format data is larger in all than the server takes in one request.";

    /// <summary>The request error of a contribution with more payloads than <see cref="SdtFormatOptionsFactory.MaxPayloads"/>.</summary>
    internal const string TooManyPayloads = "The contribution has more compositions than the server decodes in one request.";

    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly IFlatFormat _flat = flat ?? throw new ArgumentNullException(nameof(flat));
    private readonly IStructuredFormat _structured = structured ?? throw new ArgumentNullException(nameof(structured));
    private readonly SdtFormatOptionsFactory _sdtOptions = sdtOptions ?? throw new ArgumentNullException(nameof(sdtOptions));
    private readonly ContributionCommit _commit = new(
        ehrs, versionedObjects, contributions, unitOfWork, systemIds, options, timeProvider, templates, codeMemberships);

    public async Task<OpenEhrResult<SdtContributionView>> HandleAsync(CommitSdtContributionCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        TenantId.ThrowIfDefault(request.TenantId);
        ArgumentNullException.ThrowIfNull(request.TemplateId);
        ArgumentNullException.ThrowIfNull(request.Versions);
        if (!Enum.IsDefined(request.Shape))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "The request's shape is not a defined shape.");
        }

        IReadOnlyList<SdtContributionVersion> versions = request.Versions;
        if (versions.Count == 0)
        {
            return new OpenEhrProblem.Invalid([ContributionCommit.NoVersions]);
        }

        // Before any version's id is compared with the request's: neither id is bounded by the transport's checks as far as
        // this handler can tell, and a comparison costs as many characters as the ids have, for every version.
        if (CheckTemplateIds(request) is { } overlong)
        {
            return overlong;
        }

        // Admission reads only what is cheap: every version's body and operation, captured here. Each version's audit is
        // resolved (copied and validated) only once the request is admitted and its payloads parsed.
        List<string> errors = [];
        ResolvedAudit? audit = ContributionCommit.CheckEnvelope(request.ContributionUid, request.Audit, errors);
        AdmittedVersion[]? admitted = CheckVersions(request, errors);
        if (admitted is null || errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        // Bounded in all before anything is parsed: each body is bounded by the transport, but not their sum.
        if (admitted.Sum(version => (long)(version.Data?.Length ?? 0)) > ParsedSdtBody.MaxBytes)
        {
            return new OpenEhrProblem.Invalid([TooMuchData]);
        }

        int payloadCount = admitted.Count(version => version.Data is not null);
        if (payloadCount > SdtFormatOptionsFactory.MaxPayloads)
        {
            return new OpenEhrProblem.Invalid([TooManyPayloads]);
        }

        var parsed = new ParsedSdtBody?[admitted.Length];
        try
        {
            if (Parse(admitted, parsed, cancellationToken) is { } malformed)
            {
                return malformed;
            }

            // Every attempt reads only what is captured before the first await: the request's list and its versions' uids
            // and audits are the caller's, which it may change while an attempt is in flight. An audit's errors are still
            // its version's planning errors.
            VersionDescriptor[] descriptors = Describe(admitted, cancellationToken);

            // One instant for every payload and both attempts; a contribution of deletions alone decodes nothing.
            SdtFormatOptions codecOptions = _sdtOptions.Create(_timeProvider.GetUtcNow(), Math.Max(payloadCount, 1));
            var meanings = new SdtMeanings(admitted.Length);
            ImmutableArray<SdtWarningCount> warnings = [];
            OpenEhrResult<ContributionView> committed = await _commit.CommitAsync(
                request.TenantId,
                request.EhrId,
                request.ContributionUid,
                audit!,
                async pins =>
                {
                    var attempt = new SdtAttempt(pins, _flat, _structured, codecOptions, _sdtOptions);
                    OpenEhrResult<IReadOnlyList<VersionPlan>> prepared = await PrepareAsync(
                        descriptors, parsed, attempt, meanings, cancellationToken);
                    warnings = prepared.IsSuccess ? attempt.Warnings : [];
                    return prepared;
                },
                labelPlanningErrors: true,
                cancellationToken);
            return committed.Map(contribution => new SdtContributionView(contribution, warnings));
        }
        finally
        {
            foreach (ParsedSdtBody? body in parsed)
            {
                body?.Dispose();
            }
        }
    }

    // The request's template id past the bound is refused alone; otherwise each version's data past it is, labelled, all listed
    // together. Constant time per id (see TemplateIdBound); a missing version is left to the admission checks.
    private OpenEhrProblem.Invalid? CheckTemplateIds(CommitSdtContributionCommand request)
    {
        int max = options.TemplateIdMaxUtf8Bytes;
        if (TemplateIdBound.IsTooLong(request.TemplateId, max))
        {
            return new OpenEhrProblem.Invalid([TemplateIdBound.TooLong]);
        }

        List<string>? errors = null;
        for (int i = 0; i < request.Versions.Count; i++)
        {
            if (request.Versions[i]?.Data is { } data && TemplateIdBound.IsTooLong(data.TemplateId, max))
            {
                (errors ??= []).Add($"{ContributionCommit.Label(i)}: {TemplateIdBound.TooLong}");
            }
        }

        return errors is null ? null : new OpenEhrProblem.Invalid(errors);
    }

    // The request errors that need no body parsed and no audit resolved, per version, and each version as admitted: its data
    // (an owned body), its preceding version uid, its audit and the operation its change type names; null when a version is
    // missing. A version whose change type is invalid is admitted as such, and its planning reports the change type.
    private static AdmittedVersion[]? CheckVersions(CommitSdtContributionCommand request, List<string> errors)
    {
        var admitted = new AdmittedVersion[request.Versions.Count];
        bool complete = true;
        for (int i = 0; i < admitted.Length; i++)
        {
            string label = ContributionCommit.Label(i);
            if (request.Versions[i] is not { } version)
            {
                errors.Add($"{label}: {ContributionCommit.MissingVersion}");
                complete = false;
                continue;
            }

            ArgumentNullException.ThrowIfNull(version.Audit, nameof(request));
            SdtBody? data = version.Data;
            if (data is not null && (!string.Equals(data.TemplateId, request.TemplateId, StringComparison.Ordinal) || data.Shape != request.Shape))
            {
                errors.Add($"{label}: {OtherTemplateOrShape}");
            }

            OpenEhrResult<VersionOperation> operation = CommitAudits.OperationOf(version.Audit.ChangeType);
            admitted[i] = new AdmittedVersion(data, version.PrecedingVersionUid, version.Audit, operation);
            if (!operation.IsSuccess)
            {
                continue;
            }

            if (operation.Value == VersionOperation.Delete ? data is not null : data is null)
            {
                errors.Add($"{label}: {(data is null ? DataRequired : DeletionWithData)}");
            }
        }

        return complete ? admitted : null;
    }

    // Each admitted version as every attempt reads it (its preceding version uid and resolved audit, see VersionDescriptor),
    // captured synchronously before the first await; resolving an audit copies and validates its committer and description.
    private static VersionDescriptor[] Describe(AdmittedVersion[] versions, CancellationToken cancellationToken)
    {
        var descriptors = new VersionDescriptor[versions.Length];
        for (int i = 0; i < versions.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AdmittedVersion version = versions[i];
            descriptors[i] = VersionDescriptor.ForContributionVersion(version.PrecedingVersionUid, version.Audit, version.Operation);
        }

        return descriptors;
    }

    // Parses every body once, in order, into parsed (the caller disposes them); the first that does not parse is the answer.
    private static OpenEhrProblem? Parse(AdmittedVersion[] versions, ParsedSdtBody?[] parsed, CancellationToken cancellationToken)
    {
        for (int i = 0; i < versions.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (versions[i].Data is not { } data)
            {
                continue;
            }

            OpenEhrResult<ParsedSdtBody> body = ParsedSdtBody.Parse(data);
            if (body.IsSuccess)
            {
                // Owned before the check, so the caller disposes it however the command ends.
                parsed[i] = body.Value;
            }

            // Neither the body's refusal nor the next body's parse is answered to a canceled request.
            cancellationToken.ThrowIfCancellationRequested();
            if (!body.IsSuccess)
            {
                return Labelled(i, body.Problem);
            }
        }

        return null;
    }

    // One attempt's plans: every payload decoded with the attempt's pins, one after another, then every version planned.
    private static async Task<OpenEhrResult<IReadOnlyList<VersionPlan>>> PrepareAsync(
        VersionDescriptor[] versions,
        ParsedSdtBody?[] parsed,
        SdtAttempt attempt,
        SdtMeanings meanings,
        CancellationToken cancellationToken)
    {
        var plannings = new VersionPlanning?[versions.Length];
        for (int i = 0; i < versions.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            VersionDescriptor version = versions[i];
            if (parsed[i] is not { } body)
            {
                plannings[i] = VersionPlan.ContributionVersion(version);
                continue;
            }

            bool create = version.Operation is { IsSuccess: true, Value: VersionOperation.Create };
            OpenEhrResult<(CanonicalSnapshot Content, WebTemplate WebTemplate)> decoded =
                await attempt.DecodeContentAsync(body, create, cancellationToken);
            if (!decoded.IsSuccess)
            {
                return Labelled(i, decoded.Problem);
            }

            // Compared before planning, which could refuse another composition for a reason of its own.
            if (meanings.Compare(i, decoded.Value.Content, cancellationToken) is { } changed)
            {
                return changed;
            }

            plannings[i] = VersionPlan.ContributionVersion(version, decoded.Value.Content);
        }

        List<string> errors = [];
        List<string> contentErrors = [];
        List<VersionPlan> plans = ContributionCommit.PlanVersions(plannings, errors, contentErrors);
        return ContributionCommit.Refusal(errors, contentErrors) is { } refused
            ? refused
            : new OpenEhrResult<IReadOnlyList<VersionPlan>>(plans);
    }

    // A payload's refusal with its errors labelled by its version; the read and snapshot refuse only with these two kinds.
    private static OpenEhrProblem Labelled(int index, OpenEhrProblem problem)
    {
        string label = ContributionCommit.Label(index);
        return problem switch
        {
            OpenEhrProblem.Invalid invalid => new OpenEhrProblem.Invalid([.. invalid.Errors.Select(e => $"{label}: {e}")]),
            OpenEhrProblem.Unprocessable unprocessable => new OpenEhrProblem.Unprocessable([.. unprocessable.Errors.Select(e => $"{label}: {e}")]),
            _ => problem,
        };
    }

    // A version as the command admitted it: its owned body, or none, the caller's preceding version uid and audit (read only
    // before the first await) and the operation its change type names.
    private sealed record AdmittedVersion(SdtBody? Data, ObjectVersionId? PrecedingVersionUid, AuditInput Audit, OpenEhrResult<VersionOperation> Operation);
}
