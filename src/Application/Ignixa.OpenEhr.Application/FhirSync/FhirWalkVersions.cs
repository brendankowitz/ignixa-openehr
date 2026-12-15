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
/// committed receipt: such an entry is superseded, and <see cref="RunFhirSyncHandler"/> skips it.
/// </summary>
/// <remarks>
/// <para>
/// Each resource's version keys are held once, in walk order, and an entry is its resource's list and its offset in it
/// (its newer versions are the keys after that offset), so the index is linear in the walk: a copy of the later versions
/// per entry would be quadratic in a window holding many versions of one resource.
/// </para>
/// <para>
/// A negative answer is never kept: another writer (<c>$commit</c>) can commit a newer version at any moment of the run,
/// so every question reads the newer versions' receipts again, newest first. A positive one is kept for the run: a
/// committed receipt stays committed, so the newest version found committed answers for every older version of its
/// resource without a read.
/// </para>
/// <para>Belongs to one run, which asks one question at a time; not thread-safe.</para>
/// </remarks>
internal sealed class FhirWalkVersions
{
    private readonly IIngestionStore _ingestion;
    private readonly TenantId _tenantId;
    private readonly ResourceVersions[] _resources;
    private readonly int[] _offsets;

    /// <summary>Indexes <paramref name="keys"/>, the source version keys of the walk's entries in walk order.</summary>
    public FhirWalkVersions(IIngestionStore ingestion, TenantId tenantId, IReadOnlyList<SourceVersionKey> keys)
    {
        _ingestion = ingestion;
        _tenantId = tenantId;
        _resources = new ResourceVersions[keys.Count];
        _offsets = new int[keys.Count];
        var byResource = new Dictionary<SourceResourceKey, ResourceVersions>();
        for (int entry = 0; entry < keys.Count; entry++)
        {
            SourceVersionKey key = keys[entry];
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

    /// <summary>Gets whether the walk holds a newer version of the resource of entry number <paramref name="entry"/>.</summary>
    public bool HasNewer(int entry) => _offsets[entry] < _resources[entry].Keys.Count - 1;

    /// <summary>
    /// Gets whether a newer version of the resource of entry number <paramref name="entry"/> in the walk has a committed
    /// receipt, read now unless one was already found committed in this run.
    /// </summary>
    public async Task<bool> IsSupersededAsync(int entry, CancellationToken cancellationToken)
    {
        ResourceVersions versions = _resources[entry];
        int offset = _offsets[entry];
        if (versions.NewestCommitted > offset)
        {
            return true;
        }

        for (int newer = versions.Keys.Count - 1; newer > offset; newer--)
        {
            SourceReceipt? receipt = await _ingestion.GetReceiptAsync(_tenantId, versions.Keys[newer], cancellationToken).ConfigureAwait(false);
            if (receipt?.State == ReceiptState.Committed)
            {
                versions.NewestCommitted = newer;
                return true;
            }
        }

        return false;
    }

    /// <summary>One resource's version keys in walk order, and the offset of the newest found committed (-1 for none).</summary>
    private sealed class ResourceVersions
    {
        public List<SourceVersionKey> Keys { get; } = [];

        public int NewestCommitted { get; set; } = -1;
    }
}
