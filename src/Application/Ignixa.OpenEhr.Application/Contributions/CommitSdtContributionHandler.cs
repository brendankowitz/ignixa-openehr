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
using Ignixa.OpenEhr.Sdt;
using Medino;

namespace Ignixa.OpenEhr.Application.Contributions;

/// <summary>
/// Handles <see cref="CommitSdtContributionCommand"/> with the canonical contribution's machinery
/// (<see cref="CommitContributionHandler"/>: the envelope checks, the planning with the duplicate-object check, the
/// template check, the contribution uid's replay precedence, the committer's checks and the store's atomic commit), in
/// phases, the first that fails deciding the answer:
/// <list type="number">
/// <item>Before any body is parsed: no versions; the contribution uid and audit; for each version, a missing version,
/// data of another template or shape than the request's (<see cref="OtherTemplateOrShape"/>), a deletion with data
/// (<see cref="DeletionWithData"/>) and a creation or update without data (<see cref="DataRequired"/>), all
/// <see cref="OpenEhrProblem.Invalid"/> listed together; then more than 64 MiB of data in all
/// (<see cref="TooMuchData"/>), and more payloads than one attempt can share its budget between
/// (<see cref="TooManyPayloads"/>), each Invalid alone.</item>
/// <item>Each payload is parsed once, in order (<see cref="ParsedSdtBody"/>), and kept through every attempt; the first
/// that is not well-formed JSON is Invalid.</item>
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

        List<string> errors = [];
        ResolvedAudit? audit = ContributionCommit.CheckEnvelope(request.ContributionUid, request.Audit, errors);
        bool[] creates = CheckVersions(request, errors);
        if (errors.Count > 0)
        {
            return new OpenEhrProblem.Invalid(errors);
        }

        // Bounded in all before anything is parsed: each body is bounded by the transport, but not their sum.
        if (versions.Sum(version => (long)(version.Data?.Length ?? 0)) > ParsedSdtBody.MaxBytes)
        {
            return new OpenEhrProblem.Invalid([TooMuchData]);
        }

        int payloadCount = versions.Count(version => version.Data is not null);
        if (payloadCount > SdtFormatOptionsFactory.MaxPayloads)
        {
            return new OpenEhrProblem.Invalid([TooManyPayloads]);
        }

        var parsed = new ParsedSdtBody?[versions.Count];
        try
        {
            if (Parse(versions, parsed, cancellationToken) is { } malformed)
            {
                return malformed;
            }

            // One instant for every payload and both attempts; a contribution of deletions alone decodes nothing.
            SdtFormatOptions codecOptions = _sdtOptions.Create(_timeProvider.GetUtcNow(), Math.Max(payloadCount, 1));
            var meanings = new SdtMeanings(versions.Count);
            ImmutableArray<SdtWarningCount> warnings = [];
            OpenEhrResult<ContributionView> committed = await _commit.CommitAsync(
                request.TenantId,
                request.EhrId,
                request.ContributionUid,
                audit!,
                async pins =>
                {
                    var attempt = new SdtAttempt(pins, _flat, _structured, codecOptions);
                    OpenEhrResult<IReadOnlyList<VersionPlan>> prepared = await PrepareAsync(
                        versions, parsed, creates, attempt, meanings, cancellationToken);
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

    // The request errors that need no body parsed, per version; returns which versions are creations (a version whose
    // change type is invalid is not, and its planning reports the change type).
    private static bool[] CheckVersions(CommitSdtContributionCommand request, List<string> errors)
    {
        bool[] creates = new bool[request.Versions.Count];
        for (int i = 0; i < request.Versions.Count; i++)
        {
            string label = ContributionCommit.Label(i);
            if (request.Versions[i] is not { } version)
            {
                errors.Add($"{label}: {ContributionCommit.MissingVersion}");
                continue;
            }

            ArgumentNullException.ThrowIfNull(version.Audit, nameof(request));
            if (version.Data is { } data && (!string.Equals(data.TemplateId, request.TemplateId, StringComparison.Ordinal) || data.Shape != request.Shape))
            {
                errors.Add($"{label}: {OtherTemplateOrShape}");
            }

            OpenEhrResult<VersionOperation> operation = CommitAudits.OperationOf(version.Audit.ChangeType);
            if (!operation.IsSuccess)
            {
                continue;
            }

            creates[i] = operation.Value == VersionOperation.Create;
            if (operation.Value == VersionOperation.Delete ? version.Data is not null : version.Data is null)
            {
                errors.Add($"{label}: {(version.Data is null ? DataRequired : DeletionWithData)}");
            }
        }

        return creates;
    }

    // Parses every body once, in order, into parsed (the caller disposes them); the first that does not parse is the answer.
    private static OpenEhrProblem? Parse(IReadOnlyList<SdtContributionVersion> versions, ParsedSdtBody?[] parsed, CancellationToken cancellationToken)
    {
        for (int i = 0; i < versions.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (versions[i].Data is not { } data)
            {
                continue;
            }

            OpenEhrResult<ParsedSdtBody> body = ParsedSdtBody.Parse(data);
            if (!body.IsSuccess)
            {
                return Labelled(i, body.Problem);
            }

            parsed[i] = body.Value;
        }

        return null;
    }

    // One attempt's plans: every payload decoded with the attempt's pins, one after another, then every version planned.
    private static async Task<OpenEhrResult<IReadOnlyList<VersionPlan>>> PrepareAsync(
        IReadOnlyList<SdtContributionVersion> versions,
        ParsedSdtBody?[] parsed,
        bool[] creates,
        SdtAttempt attempt,
        SdtMeanings meanings,
        CancellationToken cancellationToken)
    {
        var plannings = new VersionPlanning?[versions.Count];
        for (int i = 0; i < versions.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SdtContributionVersion version = versions[i];
            if (parsed[i] is not { } body)
            {
                plannings[i] = VersionPlan.ContributionVersion(version.PrecedingVersionUid, version.Audit);
                continue;
            }

            OpenEhrResult<(CanonicalSnapshot Content, WebTemplate WebTemplate)> decoded =
                await attempt.DecodeContentAsync(body, creates[i], cancellationToken);
            if (!decoded.IsSuccess)
            {
                return Labelled(i, decoded.Problem);
            }

            // Compared before planning, which could refuse another composition for a reason of its own.
            if (meanings.Compare(i, decoded.Value.Content, cancellationToken) is { } changed)
            {
                return changed;
            }

            plannings[i] = VersionPlan.ContributionVersion(version.PrecedingVersionUid, version.Audit, decoded.Value.Content);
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
}
