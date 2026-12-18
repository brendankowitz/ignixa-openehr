// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// Creates a fresh <see cref="InMemoryOpenEhrStore"/> exposed through every port, with tenants 1 and 2 as the test's
/// (empty) tenants.
/// </summary>
internal static class InMemoryStoreFactory
{
    public static OpenEhrStoreSet Create() => Create(new InMemoryOpenEhrStore());

    /// <summary>Creates the store with an <see cref="HmacSourceKeyDigester"/> over <paramref name="purgeKeys"/> and the system clock.</summary>
    public static OpenEhrStoreSet Create(IPurgeKeyProvider purgeKeys) =>
        Create(new InMemoryOpenEhrStore(new HmacSourceKeyDigester(purgeKeys), TimeProvider.System));

    private static OpenEhrStoreSet Create(InMemoryOpenEhrStore store) =>
        new(store, store, store, store, store, store, store, new TenantId(1), new TenantId(2));
}
