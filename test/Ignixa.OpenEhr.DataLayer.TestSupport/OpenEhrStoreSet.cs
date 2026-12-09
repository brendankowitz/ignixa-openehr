// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// The storage ports of one store instance, as the contract suite uses them, and the two distinct tenants the test
/// owns. Both tenants are empty when the set is handed out; the suite uses no other tenant, so tests that share one
/// store (for example one SQL database) cannot see each other's data.
/// </summary>
public sealed record OpenEhrStoreSet(
    IOpenEhrUnitOfWork UnitOfWork,
    IEhrStore Ehrs,
    ISubjectLinkStore Subjects,
    IVersionedObjectStore VersionedObjects,
    IContributionStore Contributions,
    ITemplateStore Templates,
    IIngestionStore Ingestion,
    TenantId Tenant1,
    TenantId Tenant2);
