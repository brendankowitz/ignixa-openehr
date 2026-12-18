// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Domain.Tags;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// Everything one physical delete removes from a <see cref="TenantState"/>, discovered under the tenant's lock before the
/// first mutation, so applying it only removes and assigns.
/// </summary>
/// <param name="Objects">The versioned objects removed, with all their versions.</param>
/// <param name="RemovedContributions">The contributions removed whole.</param>
/// <param name="TrimmedContributions">The contributions kept, as they are stored after the removed references are taken out.</param>
/// <param name="TagTargets">The tagged targets (objects and versions) whose tag lists are removed.</param>
/// <param name="Receipts">The receipts removed.</param>
/// <param name="Associations">The associations removed: the keys of the source resources associated into the target.</param>
/// <param name="Provenance">
/// The versionless ingestion provenance removed: each removed or trimmed contribution that recorded an ingested source,
/// with that source.
/// </param>
/// <param name="TemplateReferences">The template reference count each template loses (one per removed COMPOSITION version naming it).</param>
/// <param name="Counts">The rows removed, by class.</param>
internal sealed record PurgePlan(
    IReadOnlyList<StoredVersionedObject> Objects,
    IReadOnlyList<Guid> RemovedContributions,
    IReadOnlyList<StoredContribution> TrimmedContributions,
    IReadOnlyList<ItemTagTarget> TagTargets,
    IReadOnlyList<SourceVersionKey> Receipts,
    IReadOnlyList<SourceResourceKey> Associations,
    IReadOnlyList<(Guid Contribution, SourceResourceKey Source)> Provenance,
    IReadOnlyDictionary<string, int> TemplateReferences,
    PurgeCounts Counts);
