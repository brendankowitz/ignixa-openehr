// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Aql;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Medino;

namespace Ignixa.OpenEhr.Application.Queries;

/// <summary>
/// Handles <see cref="StoreQueryCommand"/>. A store without the stored query port answers
/// <see cref="OpenEhrProblem.NotSupported"/> before the input is read, so nothing is validated, read or written. The
/// name, version, query type and the query text (it must parse as AQL, and a parse failure is named by its line and
/// column alone, as <see cref="ExecuteAqlQueryHandler"/> names it) are then checked, each failure a fixed
/// <see cref="OpenEhrProblem.Invalid"/> sentence that quotes no submitted value. The stored type is always <c>AQL</c>.
/// </summary>
/// <remarks>
/// An exact version is added as given, and a taken one is <see cref="OpenEhrProblem.AlreadyExists"/>. With no version or
/// a prefix the handler chooses it: the highest stored version matching the prefix with its patch incremented, or the
/// prefix completed with zeros (<c>1.0.0</c> for none) when nothing matches. The store's add is the arbiter, so when a
/// concurrent writer takes the chosen version the handler chooses again from what the store now holds, and gives up
/// with <see cref="OpenEhrProblem.AlreadyExists"/> after <see cref="MaxAttempts"/> attempts in all. A patch at
/// <see cref="int.MaxValue"/> has no next version and is <see cref="OpenEhrProblem.Invalid"/>.
/// </remarks>
public sealed class StoreQueryHandler(ITemplateStore templates, TimeProvider timeProvider)
    : IRequestHandler<StoreQueryCommand, OpenEhrResult<StoredQueryView>>
{
    /// <summary>The most times one command chooses a version and tries to add it.</summary>
    public const int MaxAttempts = 3;

    private const string QueryTypeAql = "AQL";
    private const string QueryTypeNotSupported = "Only the AQL query type is supported.";
    private const string VersionNotIncrementable = "The query version cannot be incremented.";
    private const string AlreadyExists = "A stored query with this name and version already exists.";

    private readonly ITemplateStore _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public async Task<OpenEhrResult<StoredQueryView>> HandleAsync(StoreQueryCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (StoredQueryRules.PortOf(_templates) is not { } store)
        {
            return new OpenEhrProblem.NotSupported(StoredQueryRules.StoreNotSupported);
        }

        ArgumentNullException.ThrowIfNull(request.QualifiedQueryName);
        ArgumentNullException.ThrowIfNull(request.Q);

        OpenEhrResult<QualifiedQueryName> name = StoredQueryRules.ParseName(request.QualifiedQueryName);
        if (!name.IsSuccess)
        {
            return name.Problem;
        }

        OpenEhrResult<QueryVersionPattern> version = StoredQueryRules.ParseVersion(request.Version);
        if (!version.IsSuccess)
        {
            return version.Problem;
        }

        if (request.QueryType is { } queryType && !string.Equals(queryType, QueryTypeAql, StringComparison.OrdinalIgnoreCase))
        {
            return new OpenEhrProblem.Invalid([QueryTypeNotSupported]);
        }

        if (QueryProblem(request.Q, cancellationToken) is { } queryProblem)
        {
            return queryProblem;
        }

        DateTimeOffset saved = Now();
        return version.Value.ExactVersion is { } exact
            ? await AddExactAsync(store, request.TenantId, new StoredQueryRecord(name.Value, exact, QueryTypeAql, request.Q, saved), cancellationToken)
            : await AddNextAsync(store, request, name.Value, version.Value, saved, cancellationToken);
    }

    // The parse is synchronous, so a request already canceled is not parsed.
    private static OpenEhrProblem? QueryProblem(string q, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(q))
        {
            return new OpenEhrProblem.Invalid([ExecuteAqlQueryHandler.NotValid(AqlPosition.None)]);
        }

        AqlParseResult parsed = AqlParser.Parse(q);
        return parsed.IsSuccess
            ? null
            : new OpenEhrProblem.Invalid([ExecuteAqlQueryHandler.NotValid(parsed.Issues[0].Position)]);
    }

    private static async Task<OpenEhrResult<StoredQueryView>> AddExactAsync(
        IStoredQueryStore store, TenantId tenantId, StoredQueryRecord record, CancellationToken cancellationToken) =>
        await store.AddAsync(tenantId, record, cancellationToken)
            ? StoredQueryView.From(record)
            : new OpenEhrProblem.AlreadyExists(AlreadyExists);

    private static async Task<OpenEhrResult<StoredQueryView>> AddNextAsync(
        IStoredQueryStore store,
        StoreQueryCommand request,
        QualifiedQueryName name,
        QueryVersionPattern prefix,
        DateTimeOffset saved,
        CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            StoredQueryRecord? latest = await store.GetAsync(request.TenantId, name, prefix, cancellationToken);
            QueryVersion? next = latest is null ? prefix.FirstVersion() : latest.Version.NextPatch();
            if (next is not { } version)
            {
                return new OpenEhrProblem.Invalid([VersionNotIncrementable]);
            }

            var record = new StoredQueryRecord(name, version, QueryTypeAql, request.Q, saved);
            if (await store.AddAsync(request.TenantId, record, cancellationToken))
            {
                return StoredQueryView.From(record);
            }
        }

        return new OpenEhrProblem.AlreadyExists(AlreadyExists);
    }

    private DateTimeOffset Now()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
    }
}
