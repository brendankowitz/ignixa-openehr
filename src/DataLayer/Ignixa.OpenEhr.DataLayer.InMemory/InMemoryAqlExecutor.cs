// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// The in-memory store has no query engine: every query is reported as not supported, with
/// <see cref="AqlNotSupportedScope.Store"/>.
/// </summary>
public sealed class InMemoryAqlExecutor : IAqlExecutor
{
    /// <inheritdoc />
    public Task<AqlExecutionResult> ExecuteAsync(
        TenantId tenantId,
        AqlQuery query,
        IReadOnlyDictionary<string, object?> parameters,
        int? fetch,
        int? offset,
        CancellationToken cancellationToken) =>
        InMemoryTask.Run<AqlExecutionResult>(
            () =>
            {
                TenantId.ThrowIfDefault(tenantId);
                ArgumentNullException.ThrowIfNull(query);
                ArgumentNullException.ThrowIfNull(parameters);
                return new AqlExecutionResult.NotSupported("AQL is not supported by the in-memory store.")
                {
                    Scope = AqlNotSupportedScope.Store,
                };
            },
            cancellationToken);
}
