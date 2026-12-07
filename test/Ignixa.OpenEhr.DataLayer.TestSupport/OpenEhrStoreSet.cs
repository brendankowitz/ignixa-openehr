// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>The storage ports of one store instance, as the contract suite uses them.</summary>
public sealed record OpenEhrStoreSet(
    IOpenEhrUnitOfWork UnitOfWork,
    IEhrStore Ehrs,
    ISubjectLinkStore Subjects,
    IVersionedObjectStore VersionedObjects,
    IContributionStore Contributions,
    ITemplateStore Templates,
    IIngestionStore Ingestion);
