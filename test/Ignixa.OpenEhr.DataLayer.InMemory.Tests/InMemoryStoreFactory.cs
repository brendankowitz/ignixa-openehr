// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>Creates a fresh, empty <see cref="InMemoryOpenEhrStore"/> exposed through every port.</summary>
internal static class InMemoryStoreFactory
{
    public static OpenEhrStoreSet Create()
    {
        var store = new InMemoryOpenEhrStore();
        return new OpenEhrStoreSet(store, store, store, store, store, store, store);
    }
}
