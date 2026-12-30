// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Domain.Storage;

/// <summary>Executes a parsed AQL query against a tenant's data.</summary>
public interface IAqlExecutor
{
    /// <summary>
    /// Executes <paramref name="query"/> with the bound <paramref name="parameters"/>, optionally restricted by
    /// <paramref name="fetch"/> and <paramref name="offset"/>. A query the store cannot run is reported as
    /// <see cref="AqlExecutionResult.NotSupported"/>, not thrown, with <see cref="AqlNotSupportedScope.Query"/> when the
    /// query, its values or its result size are refused and <see cref="AqlNotSupportedScope.Store"/> when the store
    /// executes no AQL at all. A query the store declines to admit now, for a
    /// transient capacity reason, is reported as <see cref="AqlExecutionResult.Busy"/>, and one it stops at its own
    /// time limit as <see cref="AqlExecutionResult.TimedOut"/>; neither is thrown.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="tenantId"/> is the default value.</exception>
    Task<AqlExecutionResult> ExecuteAsync(
        TenantId tenantId,
        AqlQuery query,
        IReadOnlyDictionary<string, object?> parameters,
        int? fetch,
        int? offset,
        CancellationToken cancellationToken);
}
