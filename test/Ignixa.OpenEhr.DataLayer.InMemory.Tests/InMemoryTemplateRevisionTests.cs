// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// The in-memory store takes a template's revision once, when the template is stored, and a commit compares the stored
/// revision: no commit encodes or hashes OPT text under the tenant lock. A text with no UTF-8 encoding (an unpaired
/// surrogate, which upload refuses but a store can still be given) has no revision, so no stated revision matches it.
/// </summary>
public sealed class InMemoryTemplateRevisionTests
{
    private const string TemplateId = "vitals";
    private const string Unencodable = "<vitals>\uD800</vitals>";

    [Fact]
    public async Task GivenAStoredTemplateWithoutAUtf8Encoding_WhenACommitStatesARevisionForIt_ThenTemplateChangedAndNothingIsApplied()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        TenantId tenant = stores.Tenant1;
        (await stores.Templates.AddAsync(tenant, new TemplateRecord(TemplateId, Unencodable, "Vitals", null, TestRm.At(0)), CancellationToken.None))
            .ShouldBeTrue();
        var ehrId = Guid.NewGuid();
        (await stores.UnitOfWork.CommitAsync(tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)), null, CancellationToken.None))
            .ShouldBeOfType<CommitResult.Committed>();
        var compositionUid = Guid.NewGuid();
        ContributionWrite planned = TestWrites.CreateComposition(ehrId, compositionUid, TestRm.At(1), templateId: TemplateId) with
        {
            ExpectedTemplates = new Dictionary<string, TemplateRevision>(StringComparer.Ordinal) { [TemplateId] = TemplateRevision.Of("<vitals/>") },
        };

        CommitResult result = await stores.UnitOfWork.CommitAsync(tenant, planned, null, CancellationToken.None);

        result.ShouldBe(new CommitResult.TemplateChanged(TemplateId));
        (await stores.VersionedObjects.GetVersionedObjectAsync(tenant, ehrId, compositionUid, CancellationToken.None)).ShouldBeNull();
    }

    [Fact]
    public async Task GivenATemplateReplacedByTextWithoutAUtf8Encoding_WhenACommitStatesTheOldRevision_ThenTemplateChanged()
    {
        OpenEhrStoreSet stores = InMemoryStoreFactory.Create();
        TenantId tenant = stores.Tenant1;
        (await stores.Templates.AddAsync(tenant, new TemplateRecord(TemplateId, "<vitals/>", "Vitals", null, TestRm.At(0)), CancellationToken.None))
            .ShouldBeTrue();
        (await stores.TemplateLifecycle.ShouldNotBeNull().ReplaceAsync(
            tenant, new TemplateRecord(TemplateId, Unencodable, "Vitals", null, TestRm.At(1)), CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Replaced>();
        var ehrId = Guid.NewGuid();
        (await stores.UnitOfWork.CommitAsync(tenant, TestWrites.NewEhr(ehrId, Guid.NewGuid(), null, TestRm.At(0)), null, CancellationToken.None))
            .ShouldBeOfType<CommitResult.Committed>();
        ContributionWrite planned = TestWrites.CreateComposition(ehrId, Guid.NewGuid(), TestRm.At(2), templateId: TemplateId) with
        {
            ExpectedTemplates = new Dictionary<string, TemplateRevision>(StringComparer.Ordinal) { [TemplateId] = TemplateRevision.Of("<vitals/>") },
        };

        (await stores.UnitOfWork.CommitAsync(tenant, planned, null, CancellationToken.None)).ShouldBe(new CommitResult.TemplateChanged(TemplateId));
    }
}
