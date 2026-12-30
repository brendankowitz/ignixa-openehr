// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics;
using System.Globalization;
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Handles <see cref="ExecuteAqlQuery"/>: checks the paging, parses the query, applies the <see cref="AqlGuardrails"/>
/// (a request above a configured maximum is refused; the configured default <c>fetch</c> is applied when the request has
/// none and the query no <c>LIMIT</c>, and the result set reports it), scopes the query to the request's EHR when one is
/// given, and runs it on the store's <see cref="IAqlExecutor"/>. The REST <c>offset</c> and <c>fetch</c> are passed to
/// the executor unchanged; it slices the window the query's <c>LIMIT</c>/<c>OFFSET</c> select and refuses, rather than
/// truncates, a result above the store's configured limits, so the rows it returns are answered as they are. Every
/// problem is a fixed sentence: none quotes the query, a parameter, the parser's or the store's reason, or the tenant; a
/// query that does not parse is named by the line and column of its first issue alone, and a refused feature by its
/// <see cref="AqlFeature"/>, only when the store marks it as public.
/// </summary>
public sealed class ExecuteAqlQueryHandler(
    IAqlExecutor aql, IEhrStore ehrs, TimeProvider timeProvider, AqlGuardrails guardrails)
    : IRequestHandler<ExecuteAqlQuery, OpenEhrResult<AqlResultSet>>
{
    private const string NegativePaging = "offset and fetch must not be negative.";
    private const string QueryNotValid = "The AQL query is not valid.";
    private const string EhrIdNotApplicable =
        "ehr_id applies only to a query whose FROM starts with an EHR that names no EHR id.";
    private const string StoreExecutesNoAql = "This server's storage does not execute AQL queries.";
    private const string ResultAboveLimit =
        "The result of the AQL query is above this server's row or size limit; select fewer or smaller values, or page with a smaller LIMIT or fetch.";
    private const string StoreBusy = "The server cannot run the query now; retry later.";
    private const string QueryTimedOut = "The server stopped the AQL query at its time limit; narrow the query, or retry later.";

    private readonly IAqlExecutor _aql = aql ?? throw new ArgumentNullException(nameof(aql));
    private readonly IEhrStore _ehrs = ehrs ?? throw new ArgumentNullException(nameof(ehrs));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly AqlGuardrails _guardrails = guardrails ?? throw new ArgumentNullException(nameof(guardrails));

    public async Task<OpenEhrResult<AqlResultSet>> HandleAsync(ExecuteAqlQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Q);
        ArgumentNullException.ThrowIfNull(request.QueryParameters);
        if (request.Offset < 0 || request.Fetch < 0)
        {
            return new OpenEhrProblem.Invalid([NegativePaging]);
        }

        // The parse below is synchronous, so a request already canceled is not parsed.
        cancellationToken.ThrowIfCancellationRequested();
        AqlParseResult parsed = AqlParser.Parse(request.Q);
        if (!parsed.IsSuccess)
        {
            return new OpenEhrProblem.Invalid([NotValid(parsed.Issues[0].Position)]);
        }

        AqlQuery query = parsed.Query;
        if (_guardrails.FindViolation(request.Fetch, query) is { } violation)
        {
            return new OpenEhrProblem.Invalid([violation]);
        }

        int? fetch = _guardrails.EffectiveFetch(request.Fetch, query);
        if (request.EhrId is { } ehrId)
        {
            OpenEhrResult<AqlQuery> scoped = await ScopeToEhrAsync(request.TenantId, query, ehrId, cancellationToken);
            if (!scoped.IsSuccess)
            {
                return scoped.Problem;
            }

            query = scoped.Value;
        }

        AqlExecutionResult result = await _aql.ExecuteAsync(
            request.TenantId, query, request.QueryParameters, fetch, request.Offset, cancellationToken);
        return result switch
        {
            AqlExecutionResult.Rows rows =>
                new AqlResultSet(request.Q, rows.Columns, rows.Values, request.Offset, fetch, Now()),
            AqlExecutionResult.NotSupported { Scope: AqlNotSupportedScope.Store } =>
                new OpenEhrProblem.NotSupported(StoreExecutesNoAql),
            AqlExecutionResult.NotSupported { Scope: AqlNotSupportedScope.Query, IsResultLimit: true } =>
                new OpenEhrProblem.Invalid([ResultAboveLimit]),
            AqlExecutionResult.NotSupported { Scope: AqlNotSupportedScope.Query } refused =>
                new OpenEhrProblem.AqlUnsupported(refused.IsFeaturePublic ? refused.Feature : null, refused.ReasonCode),
            AqlExecutionResult.NotSupported notSupported => throw new InvalidOperationException(
                $"The AQL executor returned an undefined NotSupported scope ({(int)notSupported.Scope})."),
            AqlExecutionResult.Busy => new OpenEhrProblem.ServiceUnavailable(StoreBusy),
            AqlExecutionResult.TimedOut => new OpenEhrProblem.ServiceUnavailable(QueryTimedOut),
            _ => throw new UnreachableException(),
        };
    }

    internal static string NotValid(AqlPosition position) =>
        position == AqlPosition.None
            ? QueryNotValid
            : string.Create(
                CultureInfo.InvariantCulture,
                $"The AQL query is not valid (line {position.Line}, column {position.Column}).");

    // WithEhrId replaces an existing predicate, so a query naming its own EHR id is refused rather than redirected.
    private async Task<OpenEhrResult<AqlQuery>> ScopeToEhrAsync(
        TenantId tenantId, AqlQuery query, Guid ehrId, CancellationToken cancellationToken)
    {
        AqlClassExpression from = query.From;
        if (from.RmType != "EHR" || from.EhrId is not null)
        {
            return new OpenEhrProblem.Invalid([EhrIdNotApplicable]);
        }

        if (await _ehrs.GetAsync(tenantId, ehrId, cancellationToken) is null)
        {
            return new OpenEhrProblem.EhrNotFound(ehrId);
        }

        var ehrIdPredicate = AqlEhrIdPredicate.Implicit(
            new AqlStringLiteral(ehrId.ToString("D", CultureInfo.InvariantCulture), AqlPosition.None));
        return query.WithFrom(from.WithEhrId(ehrIdPredicate));
    }

    private DateTimeOffset Now()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }
}
