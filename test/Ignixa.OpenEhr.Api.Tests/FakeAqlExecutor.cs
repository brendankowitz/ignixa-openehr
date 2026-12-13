// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using Autofac;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Api.Tests;

/// <summary>
/// An <see cref="IAqlExecutor"/> that answers every query with one result and records each call, so the AQL endpoints
/// can be driven through the real handler to answers the in-memory store never gives (rows, busy, a refused query).
/// </summary>
internal sealed class FakeAqlExecutor(AqlExecutionResult result) : IAqlExecutor
{
    public ConcurrentQueue<Call> Calls { get; } = new();

    /// <summary>Rows of one column, <c>id</c> at <c>/ehr_id/value</c>, one row per value.</summary>
    public static FakeAqlExecutor Rows(params object?[] values) =>
        new(new AqlExecutionResult.Rows([new AqlResultColumn("id", "/ehr_id/value")], [.. values.Select(value => (IReadOnlyList<object?>)[value])]));

    /// <summary>Replaces the container's <see cref="IAqlExecutor"/> with this one.</summary>
    public void Register(ContainerBuilder builder) => builder.RegisterInstance(this).As<IAqlExecutor>();

    public Task<AqlExecutionResult> ExecuteAsync(
        TenantId tenantId,
        AqlQuery query,
        IReadOnlyDictionary<string, object?> parameters,
        int? fetch,
        int? offset,
        CancellationToken cancellationToken)
    {
        Calls.Enqueue(new Call(tenantId, query, parameters, fetch, offset));

        return Task.FromResult(result);
    }

    public sealed record Call(TenantId TenantId, AqlQuery Query, IReadOnlyDictionary<string, object?> Parameters, int? Fetch, int? Offset);
}
