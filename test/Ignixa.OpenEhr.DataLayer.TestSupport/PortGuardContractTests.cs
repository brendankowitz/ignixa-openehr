// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Ignixa.OpenEhr.Domain.Templates;
using TestRm = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm;
using TestWrites = Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestWrites;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Contract of the trust-boundary guards every store must enforce, so a caller bug cannot reach another tenant's data:
/// the default <see cref="TenantId"/> is rejected by every port method.
/// </summary>
public abstract class PortGuardContractTests : OpenEhrStoreContractTestBase
{
    [Fact]
    public async Task GivenDefaultTenantId_WhenAnyPortMethodIsCalled_ThenItThrowsArgumentException()
    {
        OpenEhrStoreSet stores = await CreateStoresAsync();
        TenantId none = default;
        var ehrId = Guid.NewGuid();
        var uid = Guid.NewGuid();
        SourceVersionKey receipt = TestWrites.SourceVersion();
        CancellationToken token = CancellationToken.None;
        Dictionary<string, Func<Task>> calls = new()
        {
            ["UnitOfWork.CommitAsync"] = () => stores.UnitOfWork.CommitAsync(
                none, TestWrites.NewEhr(ehrId, uid, null, TestRm.At(1)), null, token),
            ["Ehrs.GetAsync"] = () => stores.Ehrs.GetAsync(none, ehrId, token),
            ["Subjects.FindEhrIdAsync"] = () => stores.Subjects.FindEhrIdAsync(none, SubjectA, token),
            ["VersionedObjects.GetVersionedObjectAsync"] = () => stores.VersionedObjects.GetVersionedObjectAsync(none, ehrId, uid, token),
            ["VersionedObjects.GetLatestVersionAsync"] = () => stores.VersionedObjects.GetLatestVersionAsync(none, ehrId, uid, token),
            ["VersionedObjects.GetVersionAsync"] = () => stores.VersionedObjects.GetVersionAsync(none, ehrId, TestRm.VersionId(uid, 1), token),
            ["VersionedObjects.GetVersionAtTimeAsync"] = () => stores.VersionedObjects.GetVersionAtTimeAsync(none, ehrId, uid, TestRm.At(1), token),
            ["VersionedObjects.GetVersionsAsync"] = () => stores.VersionedObjects.GetVersionsAsync(none, ehrId, uid, token),
            ["Contributions.GetAsync"] = () => stores.Contributions.GetAsync(none, ehrId, uid, token),
            ["Contributions.ExistsAsync"] = () => stores.Contributions.ExistsAsync(none, uid, token),
            ["Templates.AddAsync"] = () => stores.Templates.AddAsync(none, new TemplateRecord("t", "<t/>", null, null, TestRm.At(1)), token),
            ["Templates.GetAsync"] = () => stores.Templates.GetAsync(none, "t", token),
            ["Templates.ListAsync"] = () => stores.Templates.ListAsync(none, token),
            ["Ingestion.GetReceiptAsync"] = () => stores.Ingestion.GetReceiptAsync(none, receipt, token),
            ["Ingestion.RecordFailureAsync"] = () => stores.Ingestion.RecordFailureAsync(none, receipt, "x", 1, token),
            ["Ingestion.GetAssociationAsync"] = () => stores.Ingestion.GetAssociationAsync(none, receipt.Resource, token),
            ["Ingestion.GetCheckpointAsync"] = () => stores.Ingestion.GetCheckpointAsync(none, TestWrites.SourceEndpoint, token),
        };

        // Optional ports are guarded where the store implements them (TemplateSummaryStoreContractTests requires the port).
        if (stores.TemplateSummaries is { } summaries)
        {
            calls["TemplateSummaries.ListSummariesAsync"] = () => summaries.ListSummariesAsync(none, token);
        }

        // Likewise for the stored query port (StoredQueryStoreContractTests requires it).
        if (stores.StoredQueries is { } storedQueries)
        {
            var queryName = QualifiedQueryName.Parse("q");
            calls["StoredQueries.AddAsync"] = () => storedQueries.AddAsync(
                none, new StoredQueryRecord(queryName, default, "AQL", "SELECT 1", TestRm.At(1)), token);
            calls["StoredQueries.GetAsync"] = () => storedQueries.GetAsync(none, queryName, QueryVersionPattern.Any, token);
            calls["StoredQueries.ListAsync"] = () => storedQueries.ListAsync(none, null, token);
        }

        // Likewise for the item tag port (ItemTagStoreContractTests requires it).
        if (stores.ItemTags is { } itemTags)
        {
            var tagTarget = new ItemTagTarget(VersionedObjectKind.Composition, uid);
            calls["ItemTags.ReplaceAsync"] = () => itemTags.ReplaceAsync(none, ehrId, tagTarget, [new ItemTag("k", null, null)], token);
            calls["ItemTags.ListAsync"] = () => itemTags.ListAsync(none, ehrId, tagTarget, token);
            calls["ItemTags.DeleteAsync"] = () => itemTags.DeleteAsync(none, ehrId, tagTarget, "k", token);
            calls["ItemTags.ListByEhrAsync"] = () => itemTags.ListByEhrAsync(none, ehrId, new ItemTagFilter(null, null, null), token);
        }

        // Likewise for the template lifecycle port (TemplateLifecycleContractTests requires it).
        if (stores.TemplateLifecycle is { } lifecycle)
        {
            calls["TemplateLifecycle.ReplaceAsync"] = () => lifecycle.ReplaceAsync(
                none, new TemplateRecord("t", "<t/>", "c", null, TestRm.At(1)), token);
            calls["TemplateLifecycle.DeleteAsync"] = () => lifecycle.DeleteAsync(none, "t", token);
            calls["TemplateLifecycle.ProtectAsync"] = () => lifecycle.ProtectAsync(
                none, "fhir-connect", new Dictionary<string, TemplateRevision> { ["t"] = TemplateRevision.Of("<t/>") }, token);
            calls["TemplateLifecycle.ProvisionAsync"] = () => lifecycle.ProvisionAsync(
                none, "fhir-connect", [new TemplateRecord("t", "<t/>", "c", null, TestRm.At(1))], token);
        }

        // Likewise for the directory capability (DirectoryStoreContractTests requires it).
        if (stores.Folders is { } folders)
        {
            calls["Folders.GetDirectoryUidAsync"] = () => folders.GetDirectoryUidAsync(none, ehrId, token);
        }

        // Likewise for the physical delete capability (PhysicalDeleteContractTests requires it).
        if (stores.PhysicalDelete is { } purge)
        {
            calls["PhysicalDelete.PurgeAsync"] = () => purge.PurgeAsync(
                none, PurgeTarget.Ehr(ehrId), new PurgeAudit("admin", PurgeReason.GdprErasure), 10, token);
            calls["PhysicalDelete.GetTombstoneAsync"] = () => purge.GetTombstoneAsync(none, PurgeTarget.Ehr(ehrId), token);
            calls["PhysicalDelete.IsSourceTombstonedAsync"] = () => purge.IsSourceTombstonedAsync(none, receipt.Resource, token);
            calls["PhysicalDelete.IsSourceVersionTombstonedAsync"] = () => purge.IsSourceVersionTombstonedAsync(none, receipt, token);
        }

        foreach ((string name, Func<Task> call) in calls)
        {
            await Should.ThrowAsync<ArgumentException>(call, name);
        }
    }
}
