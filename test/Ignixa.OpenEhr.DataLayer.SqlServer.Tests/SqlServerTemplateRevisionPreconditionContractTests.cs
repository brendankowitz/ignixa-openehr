// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerTemplateRevisionPreconditionContractTests(SqlServerContractDatabase database)
    : TemplateRevisionPreconditionContractTests
{
    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenADeepCanonicalComposition_WhenCommitting_ThenItsTemplateReferenceIsKept(bool expectsRevision)
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        EhrIds ehr = await CreateEhrAsync(stores, stores.Tenant1);
        const string templateId = "deep";
        const string opt = "<opt/>";
        (await stores.Templates.AddAsync(
            stores.Tenant1, new TemplateRecord(templateId, opt, null, null, DateTimeOffset.UnixEpoch), CancellationToken.None))
            .ShouldBeTrue();
        DateTimeOffset time = TestRm.At(1);
        VersionWrite version = TestWrites.CreateCompositionVersion(Guid.NewGuid(), time, templateId: templateId);
        var composition = (Composition)version.Data!;
        Section section = AqlTestData.Section("Leaf");
        for (int i = 0; i < 36; i++)
        {
            section = AqlTestData.Section("Parent", section);
        }

        composition.Content = [section];
        ContributionWrite contribution = TestWrites.Contribution(ehr.EhrId, time, [version]) with
        {
            ExpectedTemplates = expectsRevision
                ? new Dictionary<string, TemplateRevision>(StringComparer.Ordinal) { [templateId] = TemplateRevision.Of(opt) }
                : null,
        };

        (await stores.UnitOfWork.CommitAsync(stores.Tenant1, contribution, null, CancellationToken.None))
            .ShouldBeOfType<CommitResult.Committed>();
        ITemplateLifecycle lifecycle = stores.Templates.ShouldBeAssignableTo<ITemplateLifecycle>();
        (await lifecycle.DeleteAsync(stores.Tenant1, templateId, CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Referenced>();
    }

    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();
}
