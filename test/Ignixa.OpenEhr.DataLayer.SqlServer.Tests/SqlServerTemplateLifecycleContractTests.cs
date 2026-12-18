// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Templates;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerTemplateLifecycleContractTests(SqlServerContractDatabase database) : TemplateLifecycleContractTests
{
    [SqlServerFact]
    public async Task GivenAnExistingTemplate_WhenAddingADuplicateWithMalformedOpt_ThenItReturnsFalseAndKeepsTheOriginal()
    {
        OpenEhrStoreSet stores = await AllocateStoresAsync();
        TemplateRecord original = Template("original", "<opt/>");
        (await stores.Templates.AddAsync(stores.Tenant1, original, CancellationToken.None)).ShouldBeTrue();

        (await stores.Templates.AddAsync(stores.Tenant1, Template("original", "\uD800"), CancellationToken.None)).ShouldBeFalse();

        (await stores.Templates.GetAsync(stores.Tenant1, "original", CancellationToken.None)).ShouldBe(original);
    }

    [SqlServerFact]
    public async Task GivenAnExistingTemplate_WhenProvisioningAMalformedCandidateAndAValidNewTemplate_ThenOnlyTheNewIdIsReserved()
    {
        OpenEhrStoreSet stores = await AllocateStoresAsync();
        ITemplateLifecycle lifecycle = stores.Templates.ShouldBeAssignableTo<ITemplateLifecycle>();
        TemplateRecord original = Template("original", "<opt/>");
        TemplateRecord added = Template("added", "<new/>");
        (await stores.Templates.AddAsync(stores.Tenant1, original, CancellationToken.None)).ShouldBeTrue();

        TemplateProvisionResult result = await lifecycle.ProvisionAsync(
            stores.Tenant1, "pending", [Template("original", "\uDC00"), added], CancellationToken.None);

        result.Outcomes.ShouldBe([TemplateProvisionOutcome.Differs, TemplateProvisionOutcome.Added]);
        (await lifecycle.DeleteAsync(stores.Tenant1, "original", CancellationToken.None))
            .ShouldBe(new TemplateChangeResult.Deleted(original));
        (await stores.Templates.GetAsync(stores.Tenant1, "added", CancellationToken.None)).ShouldBe(added);
        (await lifecycle.DeleteAsync(stores.Tenant1, "added", CancellationToken.None))
            .ShouldBeOfType<TemplateChangeResult.Referenced>();
    }

    [SqlServerFact]
    public async Task GivenAFreeId_WhenAddingMalformedOpt_ThenItFailsWithoutStoringTheTemplate()
    {
        OpenEhrStoreSet stores = await AllocateStoresAsync();

        await Should.ThrowAsync<EncoderFallbackException>(
            () => stores.Templates.AddAsync(stores.Tenant1, Template("invalid", "\uD800"), CancellationToken.None));

        (await stores.Templates.GetAsync(stores.Tenant1, "invalid", CancellationToken.None)).ShouldBeNull();
    }

    [SqlServerFact]
    public async Task GivenProvisionWouldStoreMalformedOpt_WhenItFollowsAReservationAndAnInsert_ThenTheWholeBatchRollsBack()
    {
        OpenEhrStoreSet stores = await AllocateStoresAsync();
        ITemplateLifecycle lifecycle = stores.Templates.ShouldBeAssignableTo<ITemplateLifecycle>();
        TemplateRecord original = Template("original", "<opt/>");
        (await stores.Templates.AddAsync(stores.Tenant1, original, CancellationToken.None)).ShouldBeTrue();

        await Should.ThrowAsync<EncoderFallbackException>(() => lifecycle.ProvisionAsync(
            stores.Tenant1, "pending", [original, Template("added", "<new/>"), Template("invalid", "\uDC00")], CancellationToken.None));

        (await stores.Templates.GetAsync(stores.Tenant1, "added", CancellationToken.None)).ShouldBeNull();
        (await stores.Templates.GetAsync(stores.Tenant1, "invalid", CancellationToken.None)).ShouldBeNull();
        (await lifecycle.DeleteAsync(stores.Tenant1, "original", CancellationToken.None))
            .ShouldBe(new TemplateChangeResult.Deleted(original));
    }

    [SqlServerFact]
    public async Task GivenAnAllowedReplacement_WhenItsOptIsMalformed_ThenTheStoredRecordAndRevisionRemain()
    {
        OpenEhrStoreSet stores = await AllocateStoresAsync();
        ITemplateLifecycle lifecycle = stores.Templates.ShouldBeAssignableTo<ITemplateLifecycle>();
        TemplateRecord original = Template("original", "<opt/>");
        (await stores.Templates.AddAsync(stores.Tenant1, original, CancellationToken.None)).ShouldBeTrue();

        await Should.ThrowAsync<EncoderFallbackException>(
            () => lifecycle.ReplaceAsync(stores.Tenant1, Template("original", "\uD800"), CancellationToken.None));

        (await stores.Templates.GetAsync(stores.Tenant1, "original", CancellationToken.None)).ShouldBe(original);
        (await lifecycle.ProtectAsync(
            stores.Tenant1, "stable", new Dictionary<string, TemplateRevision> { ["original"] = TemplateRevision.Of("<opt/>") },
            CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }

    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();

    private static TemplateRecord Template(string id, string optXml) => new(id, optXml, null, null, DateTimeOffset.UnixEpoch);
}
