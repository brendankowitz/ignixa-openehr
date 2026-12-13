// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// Creates a fresh <see cref="InMemoryOpenEhrStore"/> exposed through every port, with tenants 1 and 2 as the test's
/// (empty) tenants.
/// </summary>
internal static class InMemoryStoreFactory
{
    public static OpenEhrStoreSet Create()
    {
        var store = new InMemoryOpenEhrStore();
        return new OpenEhrStoreSet(store, store, store, store, store, store, store, new TenantId(1), new TenantId(2));
    }
}
