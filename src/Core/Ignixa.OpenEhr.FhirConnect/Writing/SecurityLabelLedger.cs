// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One top-level writer's commitments. Keys identify Coding occurrences, not links to their source resources.</summary>
internal sealed class SecurityLabelLedger
{
    private readonly Dictionary<WriteNode, WriteNode> _committed = [];
    private readonly HashSet<WriteNode> _touched = [];
    private readonly List<(WriteNode Occurrence, WriteNode Before)> _replaced = [];

    public bool Any => _committed.Count != 0;

    public void Touch(WriteNode node)
    {
        if (CodingOf(node) is { } coding)
        {
            _touched.Add(coding);
        }
    }

    public void BeforeDestructiveChange(WriteNode node, WriteJournal journal)
    {
        // Ordinary writes enrich a Coding (e.g. system then code). Replacing a Reference inside one
        // can instead erase previously committed fields; the earlier obligation must survive too.
        if (CodingOf(node) is { } coding && _committed.TryGetValue(coding, out var before))
        {
            var index = _replaced.Count;
            journal.Record(() => _replaced.RemoveAt(index));
            _replaced.Add((coding, before));
            _touched.Add(coding);
        }
    }

    public void RecordWrite(WriteNode target, WriteJournal journal)
    {
        // Whole-resource/Meta imports attach populated descendants in one operation. Read the actual
        // attached Codings, never a speculative import tree or the filtered output of Build().
        if (target.Parent is null)
        {
            foreach (var meta in target.ChildrenOf("meta"))
            {
                IncludeImports(meta);
            }
        }
        else if (FhirTargetWriter.IsResourceMeta(target))
        {
            IncludeImports(target);
        }

        foreach (var coding in _touched)
        {
            var snapshot = coding.SnapshotContent();
            if (_committed.TryGetValue(coding, out var previous))
            {
                journal.Record(() => _committed[coding] = previous);
            }
            else
            {
                journal.Record(() => _committed.Remove(coding));
            }

            _committed[coding] = snapshot;
        }

        void IncludeImports(WriteNode meta)
        {
            foreach (var coding in meta.ChildrenOf("security"))
            {
                if (coding.Populated && !_committed.ContainsKey(coding))
                {
                    _touched.Add(coding);
                }
            }
        }
    }

    public void EndWrite() => _touched.Clear();

    public bool Preserved(JsonObject owner, IReadOnlyDictionary<ContainedRef, string> ids,
        IReadOnlyDictionary<WriteNode, JsonObject> emitted, IReadOnlyDictionary<WriteNode, WriteNode> duplicates, ICollection<FhirConnectIssue> issues)
    {
        var actual = (owner["meta"] as JsonObject)?["security"] as JsonArray;
        bool unresolved = false;
        var reader = new ResourceEmitter(link =>
        {
            if (ids.TryGetValue(link, out var id))
            {
                return "#" + id;
            }

            unresolved = true;
            return null;
        }, pruneReferences: false);
        return _committed.All(pair => Matches(pair.Key, pair.Value)) && _replaced.All(pair => Matches(pair.Occurrence, pair.Before));

        bool Matches(WriteNode occurrence, WriteNode snapshot)
        {
            unresolved = false;
            var expected = reader.EmitContent(snapshot);
            var representative = duplicates.GetValueOrDefault(occurrence) ?? occurrence;
            if (!unresolved && actual is not null && emitted.TryGetValue(representative, out var json) && json.Parent == actual
                && CommittedSecurityLabel.HasContent(expected) && JsonNode.DeepEquals(expected, json))
            {
                return true;
            }

            return CommittedSecurityLabel.ReportMissing(owner, snapshot.PopulationOrigin!, issues);
        }
    }

    private static WriteNode? CodingOf(WriteNode node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if (current.Element?.Name == "security" && FhirTargetWriter.IsResourceMeta(parent))
            {
                return current;
            }
        }

        return null;
    }
}
