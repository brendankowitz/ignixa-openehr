// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

public sealed class InMemoryPhysicalDeleteContractTests : PhysicalDeleteContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync(IPurgeKeyProvider purgeKeys) =>
        Task.FromResult(InMemoryStoreFactory.Create(purgeKeys));
}
