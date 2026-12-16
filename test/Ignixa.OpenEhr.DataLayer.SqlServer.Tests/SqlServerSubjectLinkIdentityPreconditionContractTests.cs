// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerSubjectLinkIdentityPreconditionContractTests(SqlServerContractDatabase database)
    : SubjectLinkIdentityPreconditionContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();
}
