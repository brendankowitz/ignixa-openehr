// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>One owner's permanent local identities, distinct from the subset of resources eventually emitted.</summary>
internal sealed class ContainedIdentities
{
    private readonly Dictionary<ContainedRef, string> _ids = [];
    private readonly Dictionary<string, ContainedRef> _owners = new(StringComparer.Ordinal);
    private readonly HashSet<string> _retiredNames = new(StringComparer.Ordinal);
    private readonly HashSet<WriteNode> _links = [];
    private int _ordinal;

    public bool HasObservableOrder(WriteJournal journal, int totalTargets) =>
        _ids.Count < totalTargets && journal.HasReachableOrdinal(_ordinal, (long)totalTargets - _ids.Count + _retiredNames.Count);

    public ContainedRef? Resolve(string fragment) => _owners.GetValueOrDefault(fragment);

    public void RetireFragment(string fragment) => _retiredNames.Add(fragment);

    public string Assign(ContainedRef target)
    {
        if (!_ids.TryGetValue(target, out var id))
        {
            do
            {
                id = (++_ordinal).ToString(CultureInfo.InvariantCulture);
            }
            while (_retiredNames.Contains(id));
            _ids.Add(target, id);
            _owners.Add(id, target);
        }

        return id;
    }

    public void Pin(IEnumerable<ContainedRef> outputOrder)
    {
        foreach (var target in outputOrder)
        {
            Assign(target);
        }
    }

    public void RecordLink(WriteNode slot) => _links.Add(slot);

    public void RetireName(ContainedRef target)
    {
        if (target.Node.ChildrenOf("id").FirstOrDefault(n => n.Populated)?.Value?.GetValue<string>() is { } written)
        {
            _retiredNames.Add(written);
        }
    }

    public static string PathOf(WriteNode slot, bool metadata = false)
    {
        Stack<string> parts = [];
        for (WriteNode? node = slot; node is not null; node = node.Parent)
        {
            var name = node.Element?.JsonKey(node.Type!) ?? node.Type!;
            parts.Push(metadata && node == slot ? "_" + name : name);
        }

        return string.Join('.', parts);
    }

    // Keep the original write even when a successful replacement detaches the slot. Neither build-time
    // pruning nor liveness probes should lose or duplicate its positioned, value-free omission issue.
    public void ReportRetiredLinks(ICollection<FhirConnectIssue> issues)
    {
        foreach (var slot in _links.Where(slot => slot.Link!.Node.IsWithheld))
        {
            issues.Add(WriteFailure.OmittedReference.ToIssue(FhirConnectIssueSeverity.Warning, slot.PopulationOrigin!, PathOf(slot)));
        }
    }
}
