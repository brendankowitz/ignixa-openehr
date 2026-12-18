// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// The <see cref="IPurgeKeyProvider"/> with no keys for any tenant: the default until a host supplies its own, so a
/// physical delete is refused (it fails closed) rather than leaving undigested source keys.
/// </summary>
public sealed class NoPurgeKeys : IPurgeKeyProvider
{
    private NoPurgeKeys()
    {
    }

    /// <summary>Gets the single instance.</summary>
    public static NoPurgeKeys Instance { get; } = new();

    /// <inheritdoc />
    public PurgeKey? GetCurrentKey(TenantId tenantId) => null;

    /// <inheritdoc />
    public PurgeKey? FindKey(TenantId tenantId, string keyId) => null;
}
