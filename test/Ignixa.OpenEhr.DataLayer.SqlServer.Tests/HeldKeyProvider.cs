// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Signals that a key was asked for, and blocks the asker until released. The store's writes ask for keys only under the
/// tenant's write lock, so a write that is blocked here holds it.
/// </summary>
internal sealed class HeldKeyProvider : IPurgeKeyProvider, IDisposable
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(25);

    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEventSlim _released = new();

    public Task Asked => _asked.Task;

    public void Release() => _released.Set();

    public PurgeKey? GetCurrentKey(TenantId tenantId) => Hold();

    public PurgeKey? FindKey(TenantId tenantId, string keyId) => Hold();

    public void Dispose() => _released.Dispose();

    private PurgeKey Hold()
    {
        _asked.TrySetResult();
        _released.Wait(Deadline);
        return TestPurgeKeyProvider.FirstKey;
    }
}
