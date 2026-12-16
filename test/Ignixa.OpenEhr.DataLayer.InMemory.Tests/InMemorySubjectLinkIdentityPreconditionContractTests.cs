// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

public sealed class InMemorySubjectLinkIdentityPreconditionContractTests : SubjectLinkIdentityPreconditionContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => Task.FromResult(InMemoryStoreFactory.Create());
}
