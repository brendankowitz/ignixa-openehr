// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Queries;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Tags;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using ItemTag = Ignixa.OpenEhr.Domain.Tags.ItemTag;

namespace Ignixa.OpenEhr.DataLayer.InMemory;

/// <summary>
/// All data of one tenant. Every public member holds the tenant's lock for its whole duration, so a read sees a commit
/// entirely or not at all and concurrent commits are serialised. A commit first captures every serialised artefact
/// (versions, contribution) from the caller's objects, then validates against those captures alone and builds its
/// result before it changes anything, so a failed precondition or an exception leaves the state untouched. The lock is
/// reentrant on its thread, so code run by reading a caller's object can commit to the same tenant during the capture;
/// the checks that follow see what it committed.
/// </summary>
internal sealed class TenantState
{
    private static readonly Comparer<SourceVersionKey> ReceiptKeyOrder = Comparer<SourceVersionKey>.Create((x, y) => CompareKeys(x!, y!));

    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, EhrRecord> _ehrs = [];
    private readonly Dictionary<SubjectKey, Guid> _ehrBySubject = [];
    private readonly Dictionary<Guid, SubjectKey> _subjectByEhr = [];

    // Versioned object uids are unique within a tenant (a primary key), whichever EHR owns the object.
    private readonly Dictionary<Guid, StoredVersionedObject> _objects = [];

    // Each EHR's directory (IFolderStore): the uid of its one FOLDER versioned object, set with the commit that creates it
    // and never removed by a logical delete. A physical delete of a directory must remove the link together with its
    // versions and contributions, and a physical delete of an EHR must remove that EHR's link, under this same lock (else an
    // EHR created again with the same id would inherit a dangling link).
    private readonly Dictionary<Guid, Guid> _directoryByEhr = [];
    private readonly Dictionary<Guid, StoredContribution> _contributions = [];
    // Each template with the revision of its text, taken when it was stored (StoredTemplate), so commits never hash text.
    private readonly Dictionary<string, StoredTemplate> _templates = new(StringComparer.Ordinal);

    // The number of stored COMPOSITION versions naming each template id (ordinal), from their stored snapshots: a template
    // with a count is referenced (ITemplateLifecycle). Versions are never removed, so a count only grows.
    private readonly Dictionary<string, int> _templateReferences = new(StringComparer.Ordinal);

    // Each owner's protected template ids (ITemplateLifecycle.ProtectAsync), never empty: a released owner is removed. Kept
    // apart from the reference counts, so releasing a protection never frees a referenced template.
    private readonly Dictionary<string, IReadOnlySet<string>> _protections = new(StringComparer.Ordinal);

    // Keyed by the qualified name's text (string tuple members compare ordinally) and the numeric version.
    private readonly Dictionary<(string Name, QueryVersion Version), StoredQueryRecord> _storedQueries = [];

    // The ITEM_TAGs of each target (a versioned object or one of its versions), replaced as a whole list: never empty, and
    // never two tags with one key and target path.
    private readonly Dictionary<ItemTagTarget, ItemTag[]> _itemTags = [];
    private readonly Dictionary<SourceVersionKey, SourceReceipt> _receipts = [];
    private readonly Dictionary<SourceResourceKey, SourceAssociation> _associations = [];
    private readonly Dictionary<string, DateTimeOffset> _checkpoints = new(StringComparer.Ordinal);

    public CommitResult Commit(ContributionWrite contribution, IngestionWrite? ingestion)
    {
        lock (_gate)
        {
            ValidateAssociation(contribution, ingestion);
            ValidateExpectedSubjectLink(contribution);

            // Everything the commit reads from the caller's RM objects (the versions' data and audits, the contribution
            // audit) is captured before any precondition is checked, and every check that reads content (the new EHR's
            // modifiability, the subjects) reads the captured snapshot: from the first check to the last assignment only
            // store-owned snapshots and the writes' immutable fields are read, so neither a change to the caller's
            // objects nor code their reads run (which may even commit to this store, the lock being reentrant on its
            // thread) can make a check disagree with what is stored. A payload that cannot be captured is a programmer
            // error, so it throws before any precondition is looked at.
            List<StoredVersion> versions =
                [.. contribution.Versions.Select(write => StoredVersion.From(contribution.Uid, contribution.EhrId, write))];
            StoredContribution stored = StoredContribution.From(contribution, versions);
            ValidateExpectedTemplates(contribution, versions);
            // The SQL Server store's order. A commit that states a subject (ContributionWrite.ExpectedSubject, F165): the
            // EHR's existence, then the subject link, then the contribution uid. One that states none keeps the duplicate
            // contribution uid first, then the EHR's existence. Every other precondition follows.
            CommitResult? failure = contribution.ExpectedSubject is null
                ? CheckContributionUid(contribution) ?? CheckEhr(contribution)
                : CheckEhr(contribution) ?? CheckExpectedSubject(contribution, versions) ?? CheckContributionUid(contribution);
            if (failure is not null)
            {
                return failure;
            }

            ThrowIfBeforeEhrCreation(contribution);
            failure = CheckModifiable(contribution, versions);
            if (failure is not null)
            {
                return failure;
            }

            foreach (VersionWrite write in contribution.Versions)
            {
                failure = CheckVersion(contribution, write);
                if (failure is not null)
                {
                    return failure;
                }
            }

            failure = CheckSubjects(contribution.EhrId, versions)
                ?? CheckReceipt(ingestion)
                ?? CheckAssociation(ingestion)
                ?? CheckTemplates(contribution);
            if (failure is not null)
            {
                return failure;
            }

            // The last step that can throw: after it, Apply only assigns into the dictionaries.
            var committed = new CommitResult.Committed(stored.ToRecord());
            Apply(contribution, ingestion, versions, stored);
            return committed;
        }
    }

    public EhrRecord? GetEhr(Guid ehrId)
    {
        lock (_gate)
        {
            return _ehrs.GetValueOrDefault(ehrId);
        }
    }

    public Guid? FindEhrId(SubjectKey subject)
    {
        lock (_gate)
        {
            return _ehrBySubject.TryGetValue(subject, out Guid ehrId) ? ehrId : null;
        }
    }

    public VersionedObjectRecord? GetVersionedObject(Guid ehrId, Guid uid)
    {
        lock (_gate)
        {
            return FindObject(ehrId, uid)?.ToRecord();
        }
    }

    public VersionRecord? GetLatestVersion(Guid ehrId, Guid uid)
    {
        lock (_gate)
        {
            return FindObject(ehrId, uid)?.Latest.ToRecord();
        }
    }

    // The selector is a valid OBJECT_VERSION_ID (checked by the caller). Every stored uid's object id is a lower-case
    // D-form UUID (VersionWrite enforces it), so a selector spelled any other way (not a UUID, the N form, upper case)
    // names no stored object; a branch version matches no stored uid, since only trunk versions are stored.
    public VersionRecord? GetVersion(Guid ehrId, ObjectVersionId versionUid)
    {
        lock (_gate)
        {
            string objectId = versionUid.ObjectIdPart;
            if (!Guid.TryParseExact(objectId, "D", out Guid uid)
                || !string.Equals(objectId, uid.ToString("D"), StringComparison.Ordinal))
            {
                return null;
            }

            return FindObject(ehrId, uid)?.Versions
                .FirstOrDefault(v => string.Equals(v.Uid, versionUid.Value, StringComparison.Ordinal))
                ?.ToRecord();
        }
    }

    public VersionRecord? GetVersionAtTime(Guid ehrId, Guid uid, DateTimeOffset time)
    {
        lock (_gate)
        {
            return FindObject(ehrId, uid)?.Versions
                .Where(v => v.TimeCommitted <= time)
                .MaxBy(v => (v.TimeCommitted, v.Version))
                ?.ToRecord();
        }
    }

    public IReadOnlyList<VersionRecord> GetVersions(Guid ehrId, Guid uid)
    {
        lock (_gate)
        {
            return FindObject(ehrId, uid)?.Versions.Select(v => v.ToRecord()).ToArray() ?? [];
        }
    }

    public Guid? GetDirectoryUid(Guid ehrId)
    {
        lock (_gate)
        {
            return _directoryByEhr.TryGetValue(ehrId, out Guid directoryUid) ? directoryUid : null;
        }
    }

    public ContributionRecord? GetContribution(Guid ehrId, Guid contributionUid)
    {
        lock (_gate)
        {
            return _contributions.TryGetValue(contributionUid, out StoredContribution? contribution) && contribution.EhrId == ehrId
                ? contribution.ToRecord()
                : null;
        }
    }

    // Contribution uids are unique within the tenant, whichever EHR holds the contribution.
    public bool ContributionExists(Guid contributionUid)
    {
        lock (_gate)
        {
            return _contributions.ContainsKey(contributionUid);
        }
    }

    public bool AddTemplate(TemplateRecord template)
    {
        StoredTemplate stored = StoredTemplate.Of(template);
        lock (_gate)
        {
            return _templates.TryAdd(template.TemplateId, stored);
        }
    }

    public TemplateRecord? GetTemplate(string templateId)
    {
        lock (_gate)
        {
            return _templates.GetValueOrDefault(templateId)?.Record;
        }
    }

    public IReadOnlyList<TemplateRecord> ListTemplates()
    {
        lock (_gate)
        {
            return _templates.Values.Select(t => t.Record).OrderBy(t => t.TemplateId, StringComparer.Ordinal).ToArray();
        }
    }

    // The records are immutable and shared, so a summary references the stored strings and copies no OPT body.
    public IReadOnlyList<TemplateSummary> ListTemplateSummaries()
    {
        lock (_gate)
        {
            return _templates.Values.Select(t => t.Record).OrderBy(t => t.TemplateId, StringComparer.Ordinal).Select(TemplateSummary.From).ToArray();
        }
    }

    // The template, then its text (the same text is no change, referenced or not), then its references and protections,
    // under the lock that commits serialise on, so no commit naming the template can apply between the check and the change.
    public TemplateChangeResult ReplaceTemplate(TemplateRecord replacement)
    {
        StoredTemplate stored = StoredTemplate.Of(replacement);
        lock (_gate)
        {
            if (!_templates.TryGetValue(replacement.TemplateId, out StoredTemplate? current))
            {
                return new TemplateChangeResult.NotFound();
            }

            if (string.Equals(current.Record.OptXml, replacement.OptXml, StringComparison.Ordinal))
            {
                return new TemplateChangeResult.Unchanged(current.Record);
            }

            if (IsReferencedOrProtected(replacement.TemplateId))
            {
                return new TemplateChangeResult.Referenced();
            }

            _templates[replacement.TemplateId] = stored;
            return new TemplateChangeResult.Replaced(current.Record);
        }
    }

    public TemplateChangeResult DeleteTemplate(string templateId)
    {
        lock (_gate)
        {
            if (CheckTemplateChange(templateId) is { } refused)
            {
                return refused;
            }

            _templates.Remove(templateId, out StoredTemplate? previous);
            return new TemplateChangeResult.Deleted(previous!.Record);
        }
    }

    // Every stated template is checked against the stored revision before the owner's set changes, so a mismatch changes
    // nothing. The map is the caller's copy, taken before the lock.
    public TemplateProtectionResult ProtectTemplates(string owner, IReadOnlyDictionary<string, TemplateRevision> templates)
    {
        lock (_gate)
        {
            string[] mismatched =
            [
                .. templates
                    .Where(entry => !_templates.TryGetValue(entry.Key, out StoredTemplate? stored) || stored.Revision != entry.Value)
                    .Select(entry => entry.Key),
            ];
            if (mismatched.Length > 0)
            {
                return new TemplateProtectionResult(mismatched);
            }

            if (templates.Count == 0)
            {
                _protections.Remove(owner);
            }
            else
            {
                _protections[owner] = templates.Keys.ToHashSet(StringComparer.Ordinal);
            }

            return TemplateProtectionResult.Protected;
        }
    }

    // The owners with a protected set; a released owner has none, so it is not listed.
    public IReadOnlyList<string> ProtectionOwners()
    {
        lock (_gate)
        {
            return [.. _protections.Keys.Order(StringComparer.Ordinal)];
        }
    }

    // Every record is decided against the state before any is applied, then all are applied, so the call is one atomic step.
    // The records' revisions were taken before the lock (StoredTemplate); a record without one (unpaired surrogate) matches
    // nothing stored.
    public TemplateProvisionResult ProvisionTemplates(string owner, IReadOnlyList<StoredTemplate> templates)
    {
        lock (_gate)
        {
            TemplateProvisionOutcome[] outcomes = [.. templates.Select(ProvisionOutcome)];
            HashSet<string> reserved = _protections.TryGetValue(owner, out IReadOnlySet<string>? current)
                ? new(current, StringComparer.Ordinal)
                : new(StringComparer.Ordinal);
            for (int i = 0; i < templates.Count; i++)
            {
                string templateId = templates[i].Record.TemplateId;
                if (outcomes[i] == TemplateProvisionOutcome.Added)
                {
                    _templates.Add(templateId, templates[i]);
                }

                if (outcomes[i] != TemplateProvisionOutcome.Differs)
                {
                    reserved.Add(templateId);
                }
            }

            if (reserved.Count > 0)
            {
                _protections[owner] = reserved;
            }

            return new TemplateProvisionResult(outcomes);
        }
    }

    public bool AddStoredQuery(StoredQueryRecord query)
    {
        lock (_gate)
        {
            return _storedQueries.TryAdd((query.Name.Value, query.Version), query);
        }
    }

    public StoredQueryRecord? GetStoredQuery(QualifiedQueryName name, QueryVersionPattern version)
    {
        lock (_gate)
        {
            StoredQueryRecord? latest = null;
            foreach (StoredQueryRecord query in _storedQueries.Values)
            {
                if (query.Name.Equals(name)
                    && version.Matches(query.Version)
                    && (latest is null || query.Version > latest.Version))
                {
                    latest = query;
                }
            }

            return latest;
        }
    }

    // A pattern with "::" names one query; any other pattern is a prefix of the qualified text. Both compare ordinally.
    public IReadOnlyList<StoredQueryRecord> ListStoredQueries(string? namePattern)
    {
        lock (_gate)
        {
            return _storedQueries.Values
                .Where(query => MatchesNamePattern(query.Name, namePattern))
                .OrderBy(query => query.Name.Value, StringComparer.Ordinal)
                .ThenBy(query => query.Version)
                .ToArray();
        }
    }

    private static bool MatchesNamePattern(QualifiedQueryName name, string? namePattern)
    {
        if (string.IsNullOrEmpty(namePattern))
        {
            return true;
        }

        return namePattern.Contains("::", StringComparison.Ordinal)
            ? string.Equals(name.Value, namePattern, StringComparison.Ordinal)
            : name.Value.StartsWith(namePattern, StringComparison.Ordinal);
    }

    // Replace, list and delete check the EHR and the target under the same lock as their read or write, so a tag is never
    // stored for a target that is not there. The lists are validated before the lock is taken: a duplicate or an
    // over-long list is a programmer error, found before anything is looked at.
    public ItemTagResult ReplaceItemTags(Guid ehrId, ItemTagTarget target, IReadOnlyList<ItemTag> tags)
    {
        ItemTag[] replacement = [.. tags];
        ThrowIfNotStorable(replacement);
        lock (_gate)
        {
            if (CheckItemTagTarget(ehrId, target) is { } missing)
            {
                return missing;
            }

            if (replacement.Length == 0)
            {
                _itemTags.Remove(target);
            }
            else
            {
                _itemTags[target] = replacement;
            }

            return new ItemTagResult.TagList(ItemTagRecordsOf(ehrId, target));
        }
    }

    public ItemTagResult ListItemTags(Guid ehrId, ItemTagTarget target)
    {
        lock (_gate)
        {
            return CheckItemTagTarget(ehrId, target) ?? new ItemTagResult.TagList(ItemTagRecordsOf(ehrId, target));
        }
    }

    public ItemTagResult DeleteItemTag(Guid ehrId, ItemTagTarget target, string key)
    {
        lock (_gate)
        {
            if (CheckItemTagTarget(ehrId, target) is { } missing)
            {
                return missing;
            }

            ItemTag[] current = _itemTags.GetValueOrDefault(target) ?? [];
            ItemTag[] kept = [.. current.Where(tag => !string.Equals(tag.Key, key, StringComparison.Ordinal))];
            if (kept.Length == current.Length)
            {
                return new ItemTagResult.KeyNotFound();
            }

            ItemTagRecord[] removed = SortedItemTags(
                ehrId, target, current.Where(tag => string.Equals(tag.Key, key, StringComparison.Ordinal)));
            if (kept.Length == 0)
            {
                _itemTags.Remove(target);
            }
            else
            {
                _itemTags[target] = kept;
            }

            return new ItemTagResult.TagList(removed);
        }
    }

    // A scan of every tagged target of the tenant: the in-memory store is for development and tests, so no index is kept.
    public ItemTagResult ListEhrItemTags(Guid ehrId, ItemTagFilter filter)
    {
        lock (_gate)
        {
            if (!_ehrs.ContainsKey(ehrId))
            {
                return new ItemTagResult.EhrNotFound();
            }

            ItemTagRecord[] matches =
            [
                .. _itemTags
                    .Where(entry => FindObject(ehrId, entry.Key.VersionedObjectUid)?.Kind == entry.Key.Kind)
                    .SelectMany(entry => entry.Value.Select(tag => new ItemTagRecord(ehrId, entry.Key, tag)))
                    .Where(record => Matches(record.Tag, filter))
                    .Order(ItemTagRecord.CanonicalOrder),
            ];
            return new ItemTagResult.TagList(matches);
        }
    }

    public SourceReceipt? GetReceipt(SourceVersionKey key)
    {
        lock (_gate)
        {
            return _receipts.GetValueOrDefault(key);
        }
    }

    public SourceReceipt RecordFailure(SourceVersionKey key, string errorMessage, int maxAttempts)
    {
        lock (_gate)
        {
            SourceReceipt? existing = _receipts.GetValueOrDefault(key);
            if (existing?.State == ReceiptState.Committed)
            {
                return existing;
            }

            int attempts = (existing?.Attempts ?? 0) + 1;
            var updated = new SourceReceipt(
                key,
                attempts >= maxAttempts ? ReceiptState.Failed : ReceiptState.Pending,
                attempts,
                errorMessage,
                null);
            _receipts[key] = updated;
            return updated;
        }
    }

    public SourceAssociation? GetAssociation(SourceResourceKey key)
    {
        lock (_gate)
        {
            return _associations.GetValueOrDefault(key);
        }
    }

    public DateTimeOffset? GetCheckpoint(string sourceEndpoint)
    {
        lock (_gate)
        {
            return _checkpoints.TryGetValue(sourceEndpoint, out DateTimeOffset checkpoint) ? checkpoint : null;
        }
    }

    // A scan of every receipt of the tenant: the in-memory store is for development and tests, so no index is kept.
    public IReadOnlyList<SourceReceipt> ListReceipts(ReceiptState state, string? sourceEndpoint, int limit, SourceVersionKey? after)
    {
        lock (_gate)
        {
            return _receipts.Values
                .Where(r => r.State == state
                    && (sourceEndpoint is null || string.Equals(r.Key.Resource.SourceEndpoint, sourceEndpoint, StringComparison.Ordinal))
                    && (after is null || CompareKeys(r.Key, after) > 0))
                .OrderBy(r => r.Key, ReceiptKeyOrder)
                .Take(limit)
                .ToArray();
        }
    }

    // Compare-and-set under the tenant's lock: the checkpoint moves only from the value the caller read, and only forwards.
    // The lock is waited for synchronously, so a cancellation that arrived meanwhile is honoured once it is held, before
    // anything is compared or changed.
    public bool TryAdvanceCheckpoint(
        string sourceEndpoint, DateTimeOffset? expected, DateTimeOffset nextCheckpoint, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DateTimeOffset? stored = _checkpoints.TryGetValue(sourceEndpoint, out DateTimeOffset checkpoint) ? checkpoint : null;
            if (stored != expected || nextCheckpoint <= stored)
            {
                return false;
            }

            _checkpoints[sourceEndpoint] = nextCheckpoint;
            return true;
        }
    }

    private StoredVersionedObject? FindObject(Guid ehrId, Guid uid) =>
        _objects.TryGetValue(uid, out StoredVersionedObject? stored) && stored.EhrId == ehrId ? stored : null;

    private TemplateChangeResult? CheckTemplateChange(string templateId)
    {
        if (!_templates.ContainsKey(templateId))
        {
            return new TemplateChangeResult.NotFound();
        }

        return IsReferencedOrProtected(templateId) ? new TemplateChangeResult.Referenced() : null;
    }

    // Referenced by a stored COMPOSITION version, or in some owner's protected set; either refuses a change alike.
    private bool IsReferencedOrProtected(string templateId) =>
        _templateReferences.ContainsKey(templateId) || _protections.Values.Any(protectedIds => protectedIds.Contains(templateId));

    private TemplateProvisionOutcome ProvisionOutcome(StoredTemplate template) =>
        !_templates.TryGetValue(template.Record.TemplateId, out StoredTemplate? stored) ? TemplateProvisionOutcome.Added
        : stored.Revision is { } revision && revision == template.Revision ? TemplateProvisionOutcome.Existing
        : TemplateProvisionOutcome.Differs;

    // The EHR first, then the target: a versioned object of the target's kind in the EHR and, for a version target, that version.
    private ItemTagResult? CheckItemTagTarget(Guid ehrId, ItemTagTarget target)
    {
        if (!_ehrs.ContainsKey(ehrId))
        {
            return new ItemTagResult.EhrNotFound();
        }

        bool exists = FindObject(ehrId, target.VersionedObjectUid) is { } stored
            && stored.Kind == target.Kind
            && (target.VersionUid is null
                || stored.Versions.Any(version => string.Equals(version.Uid, target.VersionUid, StringComparison.Ordinal)));
        return exists ? null : new ItemTagResult.TargetNotFound();
    }

    private ItemTagRecord[] ItemTagRecordsOf(Guid ehrId, ItemTagTarget target) =>
        SortedItemTags(ehrId, target, _itemTags.GetValueOrDefault(target) ?? []);

    private static ItemTagRecord[] SortedItemTags(Guid ehrId, ItemTagTarget target, IEnumerable<ItemTag> tags) =>
        [.. tags.Select(tag => new ItemTagRecord(ehrId, target, tag)).Order(ItemTagRecord.CanonicalOrder)];

    private static bool Matches(ItemTag tag, ItemTagFilter filter) =>
        (filter.Key is null || string.Equals(tag.Key, filter.Key, StringComparison.Ordinal))
        && (filter.Value is null || string.Equals(tag.Value, filter.Value, StringComparison.Ordinal))
        && (filter.TargetPath is null || string.Equals(tag.TargetPath, filter.TargetPath, StringComparison.Ordinal));

    private static void ThrowIfNotStorable(ItemTag[] tags)
    {
        if (tags.Length > IItemTagStore.MaxTagsPerTarget)
        {
            throw new ArgumentException($"A target holds at most {IItemTagStore.MaxTagsPerTarget} tags.", nameof(tags));
        }

        HashSet<(string Key, string? TargetPath)> seen = [];
        foreach (ItemTag tag in tags)
        {
            ArgumentNullException.ThrowIfNull(tag, nameof(tags));
            if (!seen.Add((tag.Key, tag.TargetPath)))
            {
                throw new ArgumentException("Two tags have the same key and target path.", nameof(tags));
            }
        }
    }

    // IIngestionReceiptQuery's order: endpoint, resource type, logical id, version id, each ordinal.
    private static int CompareKeys(SourceVersionKey x, SourceVersionKey y)
    {
        int order = string.CompareOrdinal(x.Resource.SourceEndpoint, y.Resource.SourceEndpoint);
        order = order != 0 ? order : string.CompareOrdinal(x.Resource.ResourceType, y.Resource.ResourceType);
        order = order != 0 ? order : string.CompareOrdinal(x.Resource.LogicalId, y.Resource.LogicalId);
        return order != 0 ? order : string.CompareOrdinal(x.VersionId, y.VersionId);
    }

    // Programmer errors, so they throw before any precondition is looked at.
    private void ValidateAssociation(ContributionWrite contribution, IngestionWrite? ingestion)
    {
        SourceAssociation? association = ingestion?.Association;
        if (association is null)
        {
            return;
        }

        if (association.EhrId != contribution.EhrId)
        {
            throw new ArgumentException(
                "The association's EHR must match the contribution's EHR.",
                nameof(ingestion));
        }

        bool inContribution = contribution.Versions.Any(v => v.VersionedObjectUid == association.VersionedObjectUid);
        if (!inContribution && FindObject(contribution.EhrId, association.VersionedObjectUid) is null)
        {
            throw new ArgumentException(
                "The associated versioned object must belong to the contribution or its EHR.",
                nameof(ingestion));
        }
    }

    private CommitResult? CheckContributionUid(ContributionWrite contribution) =>
        _contributions.ContainsKey(contribution.Uid) ? new CommitResult.ContributionAlreadyExists(contribution.Uid) : null;

    private CommitResult? CheckEhr(ContributionWrite contribution)
    {
        bool exists = _ehrs.ContainsKey(contribution.EhrId);
        if (contribution.NewEhr is not null)
        {
            return exists ? new CommitResult.EhrAlreadyExists(contribution.EhrId) : null;
        }

        return exists ? null : new CommitResult.EhrNotFound(contribution.EhrId);
    }

    // A programmer error, checked once the EHR is known (CheckEhr passed): nothing is committed to an EHR before it was
    // created. A new EHR's creation time is the one it is created with; an existing EHR's never changes. Equal is allowed.
    private void ThrowIfBeforeEhrCreation(ContributionWrite contribution)
    {
        DateTimeOffset created = contribution.NewEhr?.TimeCreated ?? _ehrs[contribution.EhrId].TimeCreated;
        if (contribution.TimeCommitted < created || contribution.Versions.Any(v => v.TimeCommitted < created))
        {
            throw new ArgumentException(
                "The contribution or one of its versions is committed earlier than its EHR was created.", nameof(contribution));
        }
    }

    // Like CheckModifiable, the link in effect before this contribution decides: an existing EHR's current link (an
    // EHR_STATUS version in the contribution does not count), or a new EHR's captured status. Compared under the lock, so
    // a concurrent EHR_STATUS change cannot relink the EHR between this check and the write. A stated whole link
    // (C-DOMAIN@2) is compared with the latest EHR_STATUS's link, read from the same stored snapshot as the key, so an EHR
    // whose subject keeps its key but changes its scheme or party type no longer matches.
    private CommitResult? CheckExpectedSubject(ContributionWrite contribution, List<StoredVersion> versions)
    {
        if (contribution.ExpectedSubject is not { } expected)
        {
            return null;
        }

        StoredVersion status = contribution.NewEhr is null
            ? _objects[_ehrs[contribution.EhrId].EhrStatusUid].Latest
            : versions[NewEhrStatusIndex(contribution)];
        bool matches = status.Subject == expected
            && (contribution.ExpectedSubjectLink is not { } link || status.SubjectLink == link);
        return matches ? null : new CommitResult.SubjectLinkMismatch(contribution.EhrId);
    }

    // C-DOMAIN@2: a stated whole link names the stated key, so the two preconditions can never disagree. A programmer
    // error, checked before any precondition.
    private static void ValidateExpectedSubjectLink(ContributionWrite contribution)
    {
        if (contribution.ExpectedSubjectLink is { } link && contribution.ExpectedSubject != link.Key)
        {
            throw new ArgumentException(
                "A contribution that states an expected subject link must state its key as the expected subject.",
                nameof(contribution));
        }
    }

    // Runs before any version of the contribution is looked at, so the status the EHR had before this contribution
    // decides, even when the contribution itself changes the status. A new EHR has no earlier status: the captured
    // snapshot of the one it is created with decides.
    private CommitResult? CheckModifiable(ContributionWrite contribution, List<StoredVersion> versions)
    {
        if (!contribution.RequiresModifiableEhr)
        {
            return null;
        }

        bool modifiable = contribution.NewEhr is null
            ? _objects[_ehrs[contribution.EhrId].EhrStatusUid].Latest.EhrIsModifiable
            : versions[NewEhrStatusIndex(contribution)].EhrIsModifiable;
        return modifiable ? null : new CommitResult.EhrNotModifiable(contribution.EhrId);
    }

    // ContributionWrite guarantees a new EHR's contribution creates exactly one EHR_STATUS.
    private static int NewEhrStatusIndex(ContributionWrite contribution)
    {
        for (int i = 0; i < contribution.Versions.Count; i++)
        {
            VersionWrite write = contribution.Versions[i];
            if (write.Kind == VersionedObjectKind.EhrStatus && write.Operation == VersionOperation.Create)
            {
                return i;
            }
        }

        throw new InvalidOperationException("A new EHR's contribution creates no EHR_STATUS.");
    }

    private CommitResult? CheckVersion(ContributionWrite contribution, VersionWrite write)
    {
        if (write.Operation == VersionOperation.Create)
        {
            // An EHR has one directory, whatever its versions say (a deleted one is restored by an update, not replaced),
            // and that is the answer even when the create reuses the directory's own uid, so it is checked first.
            if (write.Kind == VersionedObjectKind.Folder && _directoryByEhr.ContainsKey(contribution.EhrId))
            {
                return new CommitResult.DirectoryAlreadyExists(contribution.EhrId);
            }

            return _objects.ContainsKey(write.VersionedObjectUid)
                ? new CommitResult.VersionedObjectAlreadyExists(write.VersionedObjectUid)
                : null;
        }

        StoredVersionedObject? stored = FindObject(contribution.EhrId, write.VersionedObjectUid);
        if (stored is null)
        {
            return new CommitResult.VersionedObjectNotFound(write.VersionedObjectUid);
        }

        if (stored.Kind != write.Kind)
        {
            return new CommitResult.KindMismatch(write.VersionedObjectUid);
        }

        StoredVersion latest = stored.Latest;
        if (!string.Equals(latest.Uid, write.ExpectedPrecedingVersionUid!.Value, StringComparison.Ordinal))
        {
            ObjectVersionId latestUid = ObjectVersionId.Parse(latest.Uid);
            return write.Operation == VersionOperation.Delete
                ? new CommitResult.NotLatest(write.VersionedObjectUid, latestUid)
                : new CommitResult.VersionConflict(write.VersionedObjectUid, latestUid);
        }

        // A programmer error, checked as soon as the predecessor is known to be the latest (so a stale selector is still
        // NotLatest or VersionConflict) and before AlreadyDeleted, so no precondition masks a backdated write. An equal
        // time is allowed (an at-time read tells such versions apart by the higher version).
        if (write.TimeCommitted < latest.TimeCommitted)
        {
            throw new ArgumentException("A version is committed earlier than the version it follows.", nameof(contribution));
        }

        // Only after the stale check: a delete following a version other than the latest is NotLatest even when the
        // latest is a deletion.
        if (write.Operation == VersionOperation.Delete && latest.LifecycleState == OpenEhrTerms.LifecycleDeleted)
        {
            return new CommitResult.AlreadyDeleted(write.VersionedObjectUid, ObjectVersionId.Parse(latest.Uid));
        }

        // A programmer error, not a precondition: the caller built the new uid from the latest version it just matched.
        return write.Uid.TrunkVersion == latest.Version + 1
            ? null
            : throw new ArgumentException(
                "A version's trunk number must be one more than its predecessor's.",
                nameof(contribution));
    }

    // The subjects are the ones captured with the versions' JSON, so the link checked and set is the one the stored status names.
    private CommitResult? CheckSubjects(Guid ehrId, List<StoredVersion> versions)
    {
        foreach (StoredVersion version in versions)
        {
            if (version.Subject is not null
                && _ehrBySubject.TryGetValue(version.Subject, out Guid linkedEhrId)
                && linkedEhrId != ehrId)
            {
                return new CommitResult.SubjectAlreadyLinked(version.Subject, linkedEhrId);
            }
        }

        return null;
    }

    private CommitResult? CheckReceipt(IngestionWrite? ingestion) =>
        ingestion is not null && _receipts.GetValueOrDefault(ingestion.Receipt)?.State == ReceiptState.Committed
            ? new CommitResult.ReceiptAlreadyCommitted(ingestion.Receipt)
            : null;

    // The stated precondition is compared with the association as it stands under the lock, so of writers that planned
    // against the same association exactly one commits; the others see the one it stored.
    private CommitResult? CheckAssociation(IngestionWrite? ingestion)
    {
        if (ingestion?.ExpectedAssociation is not { } precondition)
        {
            return null;
        }

        SourceAssociation? current = _associations.GetValueOrDefault(ingestion.Receipt.Resource);
        return current == precondition.Expected ? null : new CommitResult.AssociationConflict(current);
    }

    // A programmer error, checked on the captures before any precondition: when a map is stated, every COMPOSITION the
    // store would keep names a template the writer validated it against (the template id is read from the snapshot stored).
    private static void ValidateExpectedTemplates(ContributionWrite contribution, List<StoredVersion> versions)
    {
        if (contribution.ExpectedTemplates is not { } expected)
        {
            return;
        }

        if (versions.Any(version => version.TemplateId is { } templateId && !expected.ContainsKey(templateId)))
        {
            throw new ArgumentException(
                "A composition of the contribution names a template that is not among its expected templates.", nameof(contribution));
        }
    }

    // Last of the preconditions, under the lock that the template lifecycle takes too, so no replacement or deletion can
    // apply between this check and the write. Entries are checked in ordinal order of template id, so the one reported is
    // the same whichever order the map enumerates in.
    private CommitResult? CheckTemplates(ContributionWrite contribution)
    {
        if (contribution.ExpectedTemplates is not { } expected)
        {
            return null;
        }

        foreach ((string templateId, TemplateRevision revision) in expected.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            if (!_templates.TryGetValue(templateId, out StoredTemplate? template) || template.Revision != revision)
            {
                return new CommitResult.TemplateChanged(templateId);
            }
        }

        return null;
    }

    // Nothing below can fail: every check, every serialisation and the result were produced before the first mutation.
    private void Apply(
        ContributionWrite contribution, IngestionWrite? ingestion, List<StoredVersion> versions, StoredContribution stored)
    {
        if (contribution.NewEhr is { } newEhr)
        {
            Guid statusUid = contribution.Versions
                .Single(v => v.Kind == VersionedObjectKind.EhrStatus && v.Operation == VersionOperation.Create)
                .VersionedObjectUid;
            _ehrs[newEhr.EhrId] = new EhrRecord(newEhr.EhrId, newEhr.SystemId, newEhr.TimeCreated, statusUid);
        }

        for (int i = 0; i < versions.Count; i++)
        {
            ApplyVersion(contribution.Versions[i], versions[i]);
        }

        _contributions[stored.Uid] = stored;
        if (ingestion is not null)
        {
            ApplyIngestion(ingestion, contribution.Uid);
        }
    }

    private void ApplyVersion(VersionWrite write, StoredVersion version)
    {
        if (write.Operation == VersionOperation.Create)
        {
            _objects[write.VersionedObjectUid] =
                new StoredVersionedObject(write.VersionedObjectUid, version.EhrId, write.Kind, version);
            if (write.Kind == VersionedObjectKind.Folder)
            {
                _directoryByEhr[version.EhrId] = write.VersionedObjectUid;
            }
        }
        else
        {
            _objects[write.VersionedObjectUid].Add(version);
        }

        if (write.Kind == VersionedObjectKind.EhrStatus)
        {
            SetSubject(version.EhrId, version.Subject);
        }

        if (version.TemplateId is { } templateId)
        {
            _templateReferences[templateId] = _templateReferences.GetValueOrDefault(templateId) + 1;
        }
    }

    private void SetSubject(Guid ehrId, SubjectKey? subject)
    {
        if (_subjectByEhr.Remove(ehrId, out SubjectKey? previous))
        {
            _ehrBySubject.Remove(previous);
        }

        if (subject is not null)
        {
            _ehrBySubject[subject] = ehrId;
            _subjectByEhr[ehrId] = subject;
        }
    }

    private void ApplyIngestion(IngestionWrite ingestion, Guid contributionUid)
    {
        int priorAttempts = _receipts.GetValueOrDefault(ingestion.Receipt)?.Attempts ?? 0;
        _receipts[ingestion.Receipt] = new SourceReceipt(
            ingestion.Receipt, ReceiptState.Committed, priorAttempts, null, contributionUid);
        if (ingestion.Association is not null)
        {
            _associations[ingestion.Association.Key] = ingestion.Association;
        }

        if (ingestion.Checkpoint is { } checkpoint)
        {
            _checkpoints[ingestion.Receipt.Resource.SourceEndpoint] = checkpoint;
        }
    }
}
