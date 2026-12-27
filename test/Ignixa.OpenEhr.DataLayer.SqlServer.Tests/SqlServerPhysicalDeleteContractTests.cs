// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain.Purge;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerPhysicalDeleteContractTests(SqlServerContractDatabase database) : PhysicalDeleteContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync(IPurgeKeyProvider purgeKeys) => database.AllocateStoresAsync(purgeKeys);
}
