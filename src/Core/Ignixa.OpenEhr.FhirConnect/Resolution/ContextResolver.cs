// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Model;

namespace Ignixa.OpenEhr.FhirConnect.Resolution;

/// <summary>
/// Resolves every registered context: its references, its extension merges and its slot rules. A context with any
/// fatal issue, or depending on a sub-context that failed, is not resolved; unrelated contexts are unaffected.
/// Sub-contexts are resolved before the contexts that list them; contexts on a reference cycle fail.
/// </summary>
/// <remarks>
/// Rules that need the operational template (the sub-context template is the one embedded at the slot, the start
/// archetype matches the slot path) are not checked here; the engine checks them against the OPT.
/// </remarks>
internal sealed class ContextResolver
{
    private const string ReferenceVariable = "$reference";

    private readonly DocumentRegistry _registry;
    private readonly ExtensionMerger _merger;
    private readonly Dictionary<string, EffectiveModel> _unextended = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResolvedContext?> _resolved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CompositionReach?> _compositionReach = new(StringComparer.Ordinal);

    public ContextResolver(DocumentRegistry registry, FhirConnectLoadOptions options)
    {
        _registry = registry;
        _merger = new ExtensionMerger(registry.Origins, options);
    }

    /// <summary>Gets the number of models the composition walk has visited; lets tests check that shared work is not repeated.</summary>
    internal int SlotWalkVisits { get; private set; }

    /// <summary>Gets the characters of path text retained by the cached composition reaches; lets tests check it stays linear.</summary>
    internal long RetainedReachPathChars => RetainedChars(_compositionReach.Values.OfType<CompositionReach>());

    /// <summary>Resolves every context, adding the issues of each context, in name order, to <paramref name="issues"/>.</summary>
    public ImmutableSortedDictionary<string, ResolvedContext> ResolveAll(List<FhirConnectIssue> issues)
    {
        var contexts = _registry.Contexts;
        var edges = contexts.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)[.. pair.Value.Document.Contexts.Where(contexts.ContainsKey).Distinct(StringComparer.Ordinal)],
            StringComparer.Ordinal);
        var cycleOf = ContextCycles.Find(edges);
        var referenced = contexts.Values.SelectMany(context => context.Document.Contexts).ToHashSet(StringComparer.Ordinal);

        var issuesByContext = new SortedDictionary<string, List<FhirConnectIssue>>(StringComparer.Ordinal);
        foreach (var name in ResolutionOrder(edges, cycleOf))
        {
            var problems = new List<FhirConnectIssue>();
            var resolved = Resolve(contexts[name], cycleOf, referenced.Contains(name), problems);
            _resolved[name] = resolved;
            if (resolved is not null)
            {
                RecordCompositionReach(resolved);
            }

            issuesByContext[name] = problems;
        }

        issues.AddRange(issuesByContext.Values.SelectMany(problems => problems));
        return _resolved
            .Where(pair => pair.Value is not null)
            .ToImmutableSortedDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.Ordinal);
    }

    /// <summary>
    /// Orders contexts so every sub-context comes before the contexts listing it (Kahn's algorithm, ties by name).
    /// The references of contexts on a cycle are left out: those contexts fail anyway, and without their references
    /// the graph is acyclic, so every context is ordered.
    /// </summary>
    private static List<string> ResolutionOrder(Dictionary<string, IReadOnlyList<string>> edges, IReadOnlyDictionary<string, int> cycleOf)
    {
        var waitingOn = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = edges.Keys.ToDictionary(name => name, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var (name, references) in edges)
        {
            IReadOnlyList<string> dependencies = cycleOf.ContainsKey(name) ? [] : references;
            waitingOn[name] = dependencies.Count;
            foreach (var dependency in dependencies)
            {
                dependents[dependency].Add(name);
            }
        }

        var ready = new SortedSet<string>(waitingOn.Where(pair => pair.Value == 0).Select(pair => pair.Key), StringComparer.Ordinal);
        var order = new List<string>(edges.Count);
        while (ready.Min is { } next)
        {
            ready.Remove(next);
            order.Add(next);
            foreach (var dependent in dependents[next])
            {
                waitingOn[dependent]--;
                if (waitingOn[dependent] == 0)
                {
                    ready.Add(dependent);
                }
            }
        }

        return order.Count == edges.Count
            ? order
            : throw new InvalidOperationException("context ordering left contexts unordered although every cycle was cut");
    }

    private static bool IsCompositionArchetype(string? archetypeId)
    {
        // openEHR-EHR-COMPOSITION.report.v1: the RM type is the last '-' part before the first '.'.
        var head = archetypeId?.Split('.')[0];
        return head is not null && head[(head.LastIndexOf('-') + 1)..] == "COMPOSITION";
    }

    private static List<(int Index, string Name)> Distinct(IReadOnlyList<string> names, SourceFile file, string key, string contextName, List<FhirConnectIssue> problems)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var distinct = new List<(int, string)>(names.Count);
        for (var i = 0; i < names.Count; i++)
        {
            if (seen.Add(names[i]))
            {
                distinct.Add((i, names[i]));
            }
            else
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.ContextRule, $"/context/{key}/{i}", $"context '{contextName}': '{MessageText.Excerpt(names[i])}' is listed twice in {key}"));
            }
        }

        return distinct;
    }

    private static string Unusable(string what, string name, IEnumerable<string> files) =>
        $"{what} '{MessageText.Excerpt(name)}' is not usable; see the issues of {string.Join(", ", files)}";

    private ResolvedContext? Resolve(Registered<ContextDocument> context, IReadOnlyDictionary<string, int> cycleOf, bool referenced, List<FhirConnectIssue> problems)
    {
        var (document, file) = (context.Document, context.File);
        var name = context.Name;
        var prefix = $"context '{name}'";
        if (!document.Archetypes.Contains(document.Start))
        {
            problems.Add(file.Fatal(FhirConnectIssueCodes.ContextRule, "/context/start", $"{prefix}: start '{MessageText.Excerpt(document.Start)}' is not listed in archetypes"));
        }

        if (document.Scope == ContextScope.Sub && !referenced)
        {
            problems.Add(file.Fatal(FhirConnectIssueCodes.ContextRule, "/context/scope", $"{prefix}: a sub-context must be listed under 'contexts' of another context"));
        }

        var models = ResolveModels(document, file, prefix, problems);
        var extensions = ResolveExtensions(document, file, prefix, problems);
        var subContexts = ResolveSubContexts(document, file, prefix, cycleOf, problems);
        var effective = BuildEffectiveModels(document, models, extensions, problems);
        CheckSlots(document, prefix, effective, problems);
        CheckSubContextCreatesNoComposition(document, file, prefix, effective, problems);

        return problems.Count == 0
            ? new ResolvedContext(document, effective.ToImmutableSortedDictionary(StringComparer.Ordinal), subContexts.ToImmutableSortedDictionary(StringComparer.Ordinal), file)
            : null;
    }

    private Dictionary<string, ModelDocument> ResolveModels(ContextDocument document, SourceFile file, string prefix, List<FhirConnectIssue> problems)
    {
        var models = new Dictionary<string, ModelDocument>(StringComparer.Ordinal);
        foreach (var (i, name) in Distinct(document.Archetypes, file, "archetypes", document.Metadata.Name, problems))
        {
            var pointer = $"/context/archetypes/{i}";
            if (_registry.Models.TryGetValue(name, out var registered) && registered.Document.Kind == FhirConnectDocumentKind.Model)
            {
                models.Add(name, registered.Document);
            }
            else if (registered is not null)
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.UnresolvedReference, pointer, $"{prefix}: '{MessageText.Excerpt(name)}' in archetypes is an extension, not a model"));
            }
            else if (_registry.UnusableModels.TryGetValue(name, out var files))
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.DependencyRejected, pointer, $"{prefix}: {Unusable("model", name, files)}"));
            }
            else
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.UnresolvedReference, pointer, $"{prefix}: no model is named '{MessageText.Excerpt(name)}'"));
            }
        }

        return models;
    }

    private List<ModelDocument> ResolveExtensions(ContextDocument document, SourceFile file, string prefix, List<FhirConnectIssue> problems)
    {
        var extensions = new List<ModelDocument>();
        foreach (var (i, name) in Distinct(document.Extensions, file, "extensions", document.Metadata.Name, problems))
        {
            var pointer = $"/context/extensions/{i}";
            if (_registry.Models.TryGetValue(name, out var registered) && registered.Document.Kind == FhirConnectDocumentKind.Extension)
            {
                var extends = registered.Document.Spec.Extends!;
                if (document.Archetypes.Contains(extends))
                {
                    extensions.Add(registered.Document);
                }
                else
                {
                    problems.Add(file.Fatal(
                        FhirConnectIssueCodes.ContextRule,
                        pointer,
                        $"{prefix}: extension '{MessageText.Excerpt(name)}' extends '{MessageText.Excerpt(extends)}', which is not listed in archetypes"));
                }
            }
            else if (registered is not null)
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.UnresolvedReference, pointer, $"{prefix}: '{MessageText.Excerpt(name)}' in extensions is a model, not an extension"));
            }
            else if (_registry.UnusableModels.TryGetValue(name, out var files))
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.DependencyRejected, pointer, $"{prefix}: {Unusable("extension", name, files)}"));
            }
            else
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.UnresolvedReference, pointer, $"{prefix}: no extension is named '{MessageText.Excerpt(name)}'"));
            }
        }

        return extensions;
    }

    private Dictionary<string, ResolvedContext> ResolveSubContexts(
        ContextDocument document,
        SourceFile file,
        string prefix,
        IReadOnlyDictionary<string, int> cycleOf,
        List<FhirConnectIssue> problems)
    {
        var name = document.Metadata.Name;
        var subContexts = new Dictionary<string, ResolvedContext>(StringComparer.Ordinal);
        var onCycle = cycleOf.TryGetValue(name, out var cycle);
        var cycleReported = false;
        foreach (var (i, sub) in Distinct(document.Contexts, file, "contexts", name, problems))
        {
            var pointer = $"/context/contexts/{i}";
            if (onCycle && cycleOf.TryGetValue(sub, out var subCycle) && subCycle == cycle)
            {
                // Report the cycle once, at the first reference that stays on it; the context then fails.
                if (!cycleReported)
                {
                    problems.Add(file.Fatal(FhirConnectIssueCodes.ContextRule, pointer, $"{prefix}: the reference to '{MessageText.Excerpt(sub)}' closes a cycle of context references"));
                    cycleReported = true;
                }
            }
            else if (_registry.Contexts.ContainsKey(sub))
            {
                // Contexts off the cycle were resolved first; a context on a cycle may list one not yet resolved, and fails anyway.
                if (_resolved.TryGetValue(sub, out var resolved) && resolved is not null)
                {
                    subContexts.Add(sub, resolved);
                }
                else if (_resolved.ContainsKey(sub))
                {
                    problems.Add(file.Fatal(FhirConnectIssueCodes.DependencyRejected, pointer, $"{prefix}: sub-context '{MessageText.Excerpt(sub)}' is not usable; see its issues"));
                }
            }
            else if (_registry.UnusableContexts.TryGetValue(sub, out var files))
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.DependencyRejected, pointer, $"{prefix}: {Unusable("context", sub, files)}"));
            }
            else
            {
                problems.Add(file.Fatal(FhirConnectIssueCodes.UnresolvedReference, pointer, $"{prefix}: no context is named '{MessageText.Excerpt(sub)}'"));
            }
        }

        return subContexts;
    }

    private Dictionary<string, EffectiveModel> BuildEffectiveModels(
        ContextDocument document,
        Dictionary<string, ModelDocument> models,
        List<ModelDocument> extensions,
        List<FhirConnectIssue> problems)
    {
        var effective = new Dictionary<string, EffectiveModel>(StringComparer.Ordinal);
        foreach (var (name, model) in models)
        {
            var applied = extensions.Where(extension => extension.Spec.Extends == name).ToList();
            if (applied.Count == 0)
            {
                effective.Add(name, Unextended(model));
            }
            else if (_merger.Merge(document.Metadata.Name, model, applied, problems) is { } merged)
            {
                effective.Add(name, new EffectiveModel(model, [.. applied.Select(extension => extension.Metadata.Name)], merged));
            }
        }

        return effective;
    }

    private EffectiveModel Unextended(ModelDocument model)
    {
        if (!_unextended.TryGetValue(model.Metadata.Name, out var effective))
        {
            effective = new EffectiveModel(model, [], model.Mappings);
            _unextended.Add(model.Metadata.Name, effective);
        }

        return effective;
    }

    private void CheckSlots(
        ContextDocument document,
        string prefix,
        Dictionary<string, EffectiveModel> effective,
        List<FhirConnectIssue> problems)
    {
        var origins = _registry.Origins;
        foreach (var mapping in effective.Values.SelectMany(model => MappingTree.All(model.Mappings)))
        {
            if (mapping.SlotArchetype is { } archetype && !document.Archetypes.Contains(archetype))
            {
                problems.Add(origins.Fatal(mapping, "slotArchetype", FhirConnectIssueCodes.ContextRule, $"{prefix}: slotArchetype '{MessageText.Excerpt(archetype)}' is not listed in archetypes"));
            }

            if (mapping.SlotContext is not { } slotContext)
            {
                continue;
            }

            if (!document.Contexts.Contains(slotContext))
            {
                problems.Add(origins.Fatal(mapping, "slotContext", FhirConnectIssueCodes.ContextRule, $"{prefix}: slotContext '{MessageText.Excerpt(slotContext)}' is not listed in contexts"));
            }

            if (mapping.With.OpenEhr?.StartsWith(ReferenceVariable, StringComparison.Ordinal) == true)
            {
                problems.Add(origins.Fatal(
                    mapping,
                    "slotContext",
                    FhirConnectIssueCodes.ContextRule,
                    $"{prefix}: slotContext with openehr {ReferenceVariable} would create a separate composition, which is not supported"));
            }
        }
    }

    /// <summary>
    /// A sub-context maps into its parent's composition and must never create one. Its start model, and every model it
    /// can reach through slotArchetype (anywhere in a model's followedBy and reference mappings) or through slotContext
    /// into the contexts it lists, must not be a COMPOSITION model. Each fault found in the context's own models is
    /// reported at its slot; a fault reached through an entered context is reported at the slotContext, from that
    /// context's cached <see cref="CompositionReach"/>.
    /// </summary>
    private void CheckSubContextCreatesNoComposition(
        ContextDocument document,
        SourceFile file,
        string prefix,
        Dictionary<string, EffectiveModel> effective,
        List<FhirConnectIssue> problems)
    {
        if (document.Scope != ContextScope.Sub || !effective.TryGetValue(document.Start, out var start))
        {
            return;
        }

        const string Rule = "a sub-context must not create a composition";
        if (IsCompositionArchetype(start.Spec.OpenEhrArchetype))
        {
            problems.Add(file.Fatal(FhirConnectIssueCodes.ContextRule, "/context/start", $"{prefix}: {Rule}, but its start '{MessageText.Excerpt(start.Name)}' is a COMPOSITION model"));
            return;
        }

        var origins = _registry.Origins;
        WalkForComposition(start, effective, skipsStartCompositionSlots: false, (mapping, key, reach) =>
        {
            problems.Add(origins.Fatal(
                mapping,
                key,
                FhirConnectIssueCodes.ContextRule,
                $"{prefix}: {Rule}, but it reaches the COMPOSITION model '{MessageText.Excerpt(reach.Composition)}' through {reach.Render()}"));
            return true;
        });
    }

    /// <summary>
    /// Records what a resolved context reaches when another context enters it via slotContext, once, so every sub-context
    /// entering it reuses the result instead of walking its models again. A resolved sub-context reaches no composition
    /// (its own check passed). A root context is walked as nested: its start model's composition slot is skipped
    /// (sub-contexts.adoc), anything else reachable counts. Contexts are resolved after the contexts they list, so every
    /// entered context already has its result.
    /// </summary>
    private void RecordCompositionReach(ResolvedContext context)
    {
        CompositionReach? reach = null;
        if (context.Document.Scope == ContextScope.Root)
        {
            var start = context.Start;
            reach = IsCompositionArchetype(start.Spec.OpenEhrArchetype)
                ? new CompositionReach(new PathWitness(start.Name, null), [start.Name])
                : WalkForComposition(start, context.Models, skipsStartCompositionSlots: true, onFound: (_, _, _) => false);
        }

        _compositionReach[context.Name] = reach;
    }

    /// <summary>
    /// Walks the models of one context from <paramref name="start"/>, each (model, skip) pair once, so cycles end. A
    /// slotArchetype to a COMPOSITION model, or a slotContext into a context whose cached reach is not null, is passed to
    /// <paramref name="onFound"/> with the path from the start; the walk stops when it returns false.
    /// </summary>
    /// <returns>The first composition reached, or null when none is.</returns>
    private CompositionReach? WalkForComposition(
        EffectiveModel start,
        IReadOnlyDictionary<string, EffectiveModel> models,
        bool skipsStartCompositionSlots,
        Func<Mapping, string, CompositionReach, bool> onFound)
    {
        CompositionReach? first = null;
        var visited = new HashSet<(string Model, bool SkipsCompositionSlots)>();
        var pending = new Queue<SlotWalkStep>();
        Visit(new SlotWalkStep(start, models, null, start.Name, skipsStartCompositionSlots));
        while (pending.TryDequeue(out var step))
        {
            foreach (var mapping in Mappings(step))
            {
                if (mapping.SlotArchetype is { } archetype && step.Models.TryGetValue(archetype, out var slotted))
                {
                    if (!IsCompositionArchetype(slotted.Spec.OpenEhrArchetype))
                    {
                        Visit(new SlotWalkStep(slotted, models, step, slotted.Name, SkipsCompositionSlots: false));
                    }
                    else if (!Found(mapping, "slotArchetype", Reach(step, new PathWitness(archetype, null), [archetype])))
                    {
                        return first;
                    }
                }

                if (mapping.SlotContext is { } entered
                    && _compositionReach.TryGetValue(entered, out var nested)
                    && nested is not null
                    && !Found(mapping, "slotContext", Reach(step, new PathWitness($"context '{entered}'", nested.Path), [$"context '{entered}'", .. nested.Tail])))
                {
                    return first;
                }
            }
        }

        return first;

        bool Found(Mapping mapping, string key, CompositionReach reach)
        {
            first ??= reach;
            return onFound(mapping, key, reach);
        }

        void Visit(SlotWalkStep step)
        {
            if (visited.Add((step.Model.Name, step.SkipsCompositionSlots)))
            {
                SlotWalkVisits++;
                pending.Enqueue(step);
            }
        }
    }

    /// <summary>
    /// Builds a reach whose path runs from the walk's start through <paramref name="step"/> to <paramref name="end"/>. The
    /// context-local steps are linked in front of <paramref name="end"/>, which may be an entered context's cached path:
    /// it is shared, never copied, so a chain of contexts retains each step once.
    /// </summary>
    /// <param name="step">The step whose mapping reached the composition.</param>
    /// <param name="end">The rest of the path after <paramref name="step"/>.</param>
    /// <param name="endLabels">The labels of <paramref name="end"/>'s last steps (all of them when it is short).</param>
    private static CompositionReach Reach(SlotWalkStep step, PathWitness end, IReadOnlyList<string> endLabels)
    {
        var path = end;
        var tail = endLabels.TakeLast(CompositionReach.TailSteps).ToList();
        for (var current = step; current is not null; current = current.Previous)
        {
            path = new PathWitness(current.Label, path);
            if (tail.Count < CompositionReach.TailSteps)
            {
                tail.Insert(0, current.Label);
            }
        }

        return new CompositionReach(path, tail);
    }

    private static long RetainedChars(IEnumerable<CompositionReach> reaches)
    {
        var seen = new HashSet<PathWitness>(ReferenceEqualityComparer.Instance);
        long chars = 0;
        foreach (var reach in reaches)
        {
            chars += reach.Tail.Sum(label => (long)label.Length);
            for (var step = reach.Path; step is not null && seen.Add(step); step = step.Next)
            {
                chars += step.Label.Length;
            }
        }

        return chars;
    }

    /// <summary>
    /// The mappings of a walked model, parents before children. In the start model of a root context entered nested, a
    /// mapping slotting a COMPOSITION model is that context's composition slot, which is skipped there with everything
    /// below it (sub-contexts.adoc): it creates no composition on this path.
    /// </summary>
    private static IEnumerable<Mapping> Mappings(SlotWalkStep step)
    {
        var pending = new Stack<Mapping>(step.Model.Mappings.Reverse());
        while (pending.TryPop(out var mapping))
        {
            if (step.SkipsCompositionSlots
                && mapping.SlotArchetype is { } archetype
                && step.Models.TryGetValue(archetype, out var slotted)
                && IsCompositionArchetype(slotted.Spec.OpenEhrArchetype))
            {
                continue;
            }

            yield return mapping;
            var children = mapping.Reference is { } reference ? mapping.FollowedBy.Concat(reference.Mappings) : mapping.FollowedBy;
            foreach (var child in children.Reverse())
            {
                pending.Push(child);
            }
        }
    }
}