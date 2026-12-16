// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;

namespace Ignixa.OpenEhr.Application.FhirSync;

/// <summary>
/// For each entry of one run's walk (oldest first), whether a newer version of the same resource in the walk has a
/// committed receipt: such an entry is superseded, and <see cref="RunFhirSyncHandler"/> skips it before any work. An entry
/// whose <c>fullUrl</c> is not the source's (<see cref="FhirHistoryEntry.HasForeignFullUrl"/>) is no evidence: it claims a
/// version of the resource without being one, so its key (which may name a committed version) never supersedes another.
/// </summary>
/// <remarks>
/// <para>
/// Each resource's version keys are held once, in walk order, and an entry is its resource's list and its offset in it
/// (its newer versions are the keys after that offset), so the index is linear in the walk.
/// </para>
/// <para>
/// The receipts are read once per resource, when the first of its entries asks: newest first, stopping at the first
/// committed one, so at most one read per version of the walk for the whole run, and every later question about the
/// resource is answered from memory. The answer is not refreshed: it is a pre-filter that only ever skips (a committed
/// receipt stays committed), and it is not what keeps an older version from overwriting a newer one another writer
/// commits during the run; the committer orders every write against the stored composition's source version, atomically
/// with the write (<see cref="FhirIntegration.FhirSourceCommitter"/>). A newer version of the walk is never
/// committed by the run itself before an older one asks, since a run handles its entries oldest first.
/// </para>
/// <para>Belongs to one run, which asks one question at a time; not thread-safe.</para>
/// </remarks>
internal sealed class FhirWalkVersions
{
    private readonly IIngestionStore _ingestion;
    private readonly TenantId _tenantId;
    private readonly ResourceVersions[] _resources;
    private readonly int[] _offsets;

    /// <summary>
    /// Indexes <paramref name="keys"/>, the source version keys of the walk's entries in walk order, null for an entry that
    /// is no evidence (a foreign one, which is never asked about).
    /// </summary>
    public FhirWalkVersions(IIngestionStore ingestion, TenantId tenantId, IReadOnlyList<SourceVersionKey?> keys)
    {
        _ingestion = ingestion;
        _tenantId = tenantId;
        _resources = new ResourceVersions[keys.Count];
        _offsets = new int[keys.Count];
        var byResource = new Dictionary<SourceResourceKey, ResourceVersions>();
        for (int entry = 0; entry < keys.Count; entry++)
        {
            if (keys[entry] is not { } key)
            {
                continue;
            }

            if (!byResource.TryGetValue(key.Resource, out ResourceVersions? versions))
            {
                versions = new ResourceVersions();
                byResource[key.Resource] = versions;
            }

            _resources[entry] = versions;
            _offsets[entry] = versions.Keys.Count;
            versions.Keys.Add(key);
        }
    }

    /// <summary>
    /// Gets whether a newer version of the resource of entry number <paramref name="entry"/> in the walk has a committed
    /// receipt, as read when the first entry of the resource asked (see the remarks). Never asked of an entry indexed
    /// without a key.
    /// </summary>
    public async Task<bool> IsSupersededAsync(int entry, CancellationToken cancellationToken)
    {
        ResourceVersions versions = _resources[entry];
        if (versions.NewestCommitted is not { } newest)
        {
            newest = await NewestCommittedAsync(versions, cancellationToken).ConfigureAwait(false);
            versions.NewestCommitted = newest;
        }

        return newest > _offsets[entry];
    }

    // The offset of the newest version with a committed receipt, or -1 when none has one.
    private async Task<int> NewestCommittedAsync(ResourceVersions versions, CancellationToken cancellationToken)
    {
        for (int version = versions.Keys.Count - 1; version >= 0; version--)
        {
            SourceReceipt? receipt = await _ingestion.GetReceiptAsync(_tenantId, versions.Keys[version], cancellationToken).ConfigureAwait(false);
            if (receipt?.State == ReceiptState.Committed)
            {
                return version;
            }
        }

        return -1;
    }

    /// <summary>One resource's version keys in walk order, and the offset of its newest committed version once read.</summary>
    private sealed class ResourceVersions
    {
        public List<SourceVersionKey> Keys { get; } = [];

        // Null until the receipts are read; then the offset of the newest committed version, or -1 for none.
        public int? NewestCommitted { get; set; }
    }
}
