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

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// An <see cref="IAqlExecutor"/> that answers every query with one result and records each call. The in-memory store
/// executes no AQL, so this is how the round trips reach rows, or a refused query, through the real handlers.
/// </summary>
internal sealed class FixedAqlExecutor(AqlExecutionResult result) : IAqlExecutor
{
    public ConcurrentQueue<Call> Calls { get; } = new();

    /// <summary>One column, <c>id</c> at <c>/ehr_id/value</c>, and one row per value.</summary>
    public static FixedAqlExecutor Rows(params string[] values) =>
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
        Calls.Enqueue(new Call(query, parameters, fetch, offset));

        return Task.FromResult(result);
    }

    public sealed record Call(AqlQuery Query, IReadOnlyDictionary<string, object?> Parameters, int? Fetch, int? Offset);
}
