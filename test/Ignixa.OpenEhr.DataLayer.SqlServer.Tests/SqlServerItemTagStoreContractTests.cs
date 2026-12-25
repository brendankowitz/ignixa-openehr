// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Tags;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

[Collection(SqlServerContractSuites.Name)]
[Trait("Category", "Integration")]
public sealed class SqlServerItemTagStoreContractTests(SqlServerContractDatabase database) : ItemTagStoreContractTests
{
    protected override Task<OpenEhrStoreSet> AllocateStoresAsync() => database.AllocateStoresAsync();

    [SqlServerFact]
    public async Task GivenTagsWithPaddedText_WhenFilteredOrDeleted_ThenOnlyExactTextMatches()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull();
        EhrIds ehr = await CreateEhrAsync(stores, Tenant1);
        var target = new ItemTagTarget(VersionedObjectKind.EhrStatus, ehr.StatusUid);
        var plain = new ItemTag("key", "value", "/path");
        var padded = new ItemTag("key", "value ", "/path ");
        await tags.ReplaceAsync(Tenant1, ehr.EhrId, target, [padded, plain], CancellationToken.None);

        Tags(await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new(null, "value", null), CancellationToken.None))
            .ShouldBe([plain]);
        Tags(await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new(null, "value ", null), CancellationToken.None))
            .ShouldBe([padded]);
        Tags(await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new(null, null, "/path "), CancellationToken.None))
            .ShouldBe([padded]);
        Tags(await tags.ListByEhrAsync(Tenant1, ehr.EhrId, new("key ", null, null), CancellationToken.None))
            .ShouldBeEmpty();
        (await tags.DeleteAsync(Tenant1, ehr.EhrId, target, "key ", CancellationToken.None))
            .ShouldBeOfType<ItemTagResult.KeyNotFound>();
        Tags(await tags.ListAsync(Tenant1, ehr.EhrId, target, CancellationToken.None)).ShouldBe([plain, padded]);
    }

    [SqlServerFact]
    public async Task GivenAnExistingVersion_WhenNamedUnderAnotherEhrOrSystem_ThenItIsNotATagTarget()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull();
        EhrIds owner = await CreateEhrAsync(stores, Tenant1);
        EhrIds other = await CreateEhrAsync(stores, Tenant1);
        var version = new ItemTagTarget(VersionedObjectKind.EhrStatus, owner.StatusUid, VersionText(owner.StatusUid, 1));
        var wrongSystem = new ItemTagTarget(
            VersionedObjectKind.EhrStatus, owner.StatusUid, OpenEhrTestRm.VersionId(owner.StatusUid, 1, "other-system").Value);
        var original = new ItemTag("key", "original", null);
        await tags.ReplaceAsync(Tenant1, owner.EhrId, version, [original], CancellationToken.None);

        foreach ((Guid ehrId, ItemTagTarget target) in new[] { (other.EhrId, version), (owner.EhrId, wrongSystem) })
        {
            (await tags.ListAsync(Tenant1, ehrId, target, CancellationToken.None)).ShouldBeOfType<ItemTagResult.TargetNotFound>();
            (await tags.ReplaceAsync(Tenant1, ehrId, target, [], CancellationToken.None)).ShouldBeOfType<ItemTagResult.TargetNotFound>();
            (await tags.DeleteAsync(Tenant1, ehrId, target, "key", CancellationToken.None)).ShouldBeOfType<ItemTagResult.TargetNotFound>();
        }

        Tags(await tags.ListAsync(Tenant1, owner.EhrId, version, CancellationToken.None)).ShouldBe([original]);
    }

    [SqlServerFact]
    public async Task GivenAnInsertFailsDuringReplacement_WhenReadBack_ThenTheOldListIsIntact()
    {
        await using var databases = new SqlServerTestDatabases();
        string connectionString = await StoreSeedRows.DeployAsync(databases);
        var store = new SqlServerOpenEhrStore(_ => connectionString);
        var tenant = new TenantId(1);
        var stores = new OpenEhrStoreSet(store, store, store, store, store, store, store, tenant, new TenantId(2));
        IItemTagStore tags = stores.ItemTags.ShouldNotBeNull();
        EhrIds ehr = await CreateEhrAsync(stores, tenant);
        var target = new ItemTagTarget(VersionedObjectKind.EhrStatus, ehr.StatusUid);
        var original = new ItemTag("old", null, null);
        await tags.ReplaceAsync(tenant, ehr.EhrId, target, [original], CancellationToken.None);
        await TestSql.ExecuteAsync(connectionString, "ALTER TABLE dbo.ItemTag ADD CHECK ([TagKey] <> N'reject-me');");

        SqlException failure = await Should.ThrowAsync<SqlException>(() => tags.ReplaceAsync(
            tenant, ehr.EhrId, target, [new("first", null, null), new("reject-me", null, null)], CancellationToken.None));

        failure.Number.ShouldBe(547);
        Tags(await tags.ListAsync(tenant, ehr.EhrId, target, CancellationToken.None)).ShouldBe([original]);
    }

    private static IReadOnlyList<ItemTag> Tags(ItemTagResult result) =>
        [.. result.ShouldBeOfType<ItemTagResult.TagList>().Records.Select(record => record.Tag)];
}
