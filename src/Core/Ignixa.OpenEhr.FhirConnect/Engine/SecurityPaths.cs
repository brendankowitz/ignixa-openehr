// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Before selection can fail, propagate possible label owners from writes to their callers. A reference introduces
/// a new relative root; a slot rebinds both anchors. Propagating only newly discovered site bits reaches a fixed
/// point even for mutually recursive slots. Decisions belong to the effective context, not the shared base model.
/// </summary>
internal sealed class SecurityPaths
{
    private const SecuritySite MetadataSites = SecuritySite.Meta | SecuritySite.Label;
    private const SecuritySite ValueSites = SecuritySite.Resource | MetadataSites;
    private readonly Dictionary<(ResolvedContext, Mapping), Frame> _frames = [];
    private readonly Dictionary<Mapping, SecurityTargets[]> _manual = [];
    private readonly Dictionary<ManualMapping, SecurityTargets[]> _entries = [];

    public SecurityTargets For(ResolvedContext context, Mapping mapping) => _frames[(context, mapping)].Targets;

    public SecurityTargets[] RemainingItems(Mapping mapping) => _manual[mapping];

    public SecurityTargets[] RemainingEntries(ManualMapping item) => _entries[item];

    public void Classify(ResolvedContext root)
    {
        Queue<Frame> changed = [];
        HashSet<ResolvedContext> visited = [];
        Dictionary<(ResolvedContext, EffectiveModel), Frame> modelFrames = [];
        Stack<ResolvedContext> contexts = new([root]);
        while (contexts.TryPop(out var context))
        {
            if (!visited.Add(context))
            {
                continue;
            }

            foreach (var sub in context.SubContexts.Values)
            {
                contexts.Push(sub);
            }

            foreach (var model in context.Models.Values.Where(m => m.Spec.Unidirectional != MappingDirection.FhirToOpenEhr))
            {
                foreach (var mapping in model.Mappings)
                {
                    Get(context, mapping).Parents.Add((ModelFrame(context, model), Edge.FollowedBy));
                    Visit(context, mapping);
                }
            }
        }

        while (changed.TryDequeue(out var child))
        {
            foreach (var (parent, edge) in child.Parents)
            {
                var targets = parent.Targets | parent.FromChild(child.Targets, edge);
                if (targets != parent.Targets)
                {
                    parent.Targets = targets;
                    changed.Enqueue(parent);
                }
            }
        }

        Frame ModelFrame(ResolvedContext context, EffectiveModel model)
        {
            if (!modelFrames.TryGetValue((context, model), out var frame))
            {
                modelFrames.Add((context, model), frame = new Frame(null));
            }

            return frame;
        }

        Frame Get(ResolvedContext context, Mapping mapping)
        {
            if (!_frames.TryGetValue((context, mapping), out var frame))
            {
                _frames.Add((context, mapping), frame = new Frame(mapping.With.Fhir));
            }

            return frame;
        }

        void Visit(ResolvedContext context, Mapping mapping)
        {
            var frame = Get(context, mapping);
            if (mapping.Unidirectional == MappingDirection.FhirToOpenEhr)
            {
                return;
            }

            var writes = mapping.With.Value is not null || (mapping.Type != MappingType.None && mapping.Manual.Count == 0
                && mapping.Reference is null && mapping.SlotArchetype is null && mapping.SlotContext is null);
            frame.Targets = frame.Path.Owners(writes ? ValueSites : MetadataSites);
            if (mapping.Manual.Count > 0)
            {
                var items = _manual[mapping] = new SecurityTargets[mapping.Manual.Count + 1];
                for (var i = mapping.Manual.Count - 1; i >= 0; i--)
                {
                    var item = mapping.Manual[i];
                    items[i] = items[i + 1];
                    if (item.Unidirectional == MappingDirection.FhirToOpenEhr)
                    {
                        continue;
                    }

                    var entries = _entries[item] = new SecurityTargets[item.Fhir.Count + 1];
                    for (var j = item.Fhir.Count - 1; j >= 0; j--)
                    {
                        entries[j] = entries[j + 1] | new SecurityTarget(item.Fhir[j].Path).Owners(ValueSites);
                    }

                    items[i] |= entries[0];
                }

                frame.Targets |= frame.FromChild(items[0], Edge.FollowedBy);
            }

            if (frame.Targets != default)
            {
                changed.Enqueue(frame);
            }

            foreach (var nested in mapping.FollowedBy)
            {
                Get(context, nested).Parents.Add((frame, Edge.FollowedBy));
                Visit(context, nested);
            }

            foreach (var nested in mapping.Reference?.Mappings ?? [])
            {
                Get(context, nested).Parents.Add((frame, Edge.Reference));
                Visit(context, nested);
            }

            var slotContext = mapping.SlotContext is { } sub ? context.SubContexts[sub] : context;
            var slot = mapping.SlotArchetype is { } name ? context.Models[name] : mapping.SlotContext is null ? null : slotContext.Start;
            if (slot is not null && slot.Spec.Unidirectional != MappingDirection.FhirToOpenEhr)
            {
                ModelFrame(slotContext, slot).Parents.Add((frame, Edge.Slot));
            }
        }
    }

    private enum Edge { FollowedBy, Reference, Slot }

    private sealed class Frame(string? path)
    {
        public SecurityTarget Path { get; } = new(path);
        public List<(Frame Parent, Edge Edge)> Parents { get; } = [];
        public SecurityTargets Targets { get; set; }

        public SecurityTargets FromChild(SecurityTargets child, Edge edge)
        {
            var owners = Rebind(child.Resource, child.Root, edge);
            if ((child.ResourceEntry | child.RootEntry) == 0)
            {
                return owners;
            }

            var entries = Rebind(child.ResourceEntry, child.RootEntry, edge);
            return owners with { ResourceEntry = owners.ResourceEntry | entries.Resource, RootEntry = owners.RootEntry | entries.Root };
        }

        private SecurityTargets Rebind(SecuritySite resource, SecuritySite root, Edge edge) => edge switch
        {
            Edge.Slot => Path.Owners(root | resource),
            Edge.Reference => new SecurityTargets(resource, 0) | Path.Owners((root & SecuritySite.Resource) != 0 ? SecuritySite.Any : 0),
            _ => new SecurityTargets(resource, 0) | Path.Owners(root),
        };
    }
}
