// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.Application.Admin;

/// <summary>
/// A development <see cref="IPurgeKeyProvider"/>: one random purge key per instance, the same for every tenant, never
/// written anywhere. A host opts in (the LocalDemo host over the in-memory store) by registering it as the
/// <see cref="IPurgeKeyProvider"/> singleton; it is never registered by default. It suits only data that does not outlive
/// the process: a durable store's tombstones would name a key id no later process has, so their checks fail closed
/// (<see cref="PurgeKeyUnavailableException"/>). Production supplies its own provider with durable, retained keys.
/// </summary>
public sealed class EphemeralPurgeKeyProvider : IPurgeKeyProvider
{
    private readonly PurgeKey _key = NewKey();

    /// <inheritdoc />
    public PurgeKey? GetCurrentKey(TenantId tenantId) => _key;

    /// <inheritdoc />
    public PurgeKey? FindKey(TenantId tenantId, string keyId) =>
        string.Equals(keyId, _key.KeyId, StringComparison.Ordinal) ? _key : null;

    private static PurgeKey NewKey()
    {
        byte[] material = RandomNumberGenerator.GetBytes(PurgeKey.MinKeyBytes);
        try
        {
            return new PurgeKey("ephemeral-" + Guid.NewGuid().ToString("N"), material);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
        }
    }
}
