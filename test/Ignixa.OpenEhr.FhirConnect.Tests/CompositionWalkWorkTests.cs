// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;
using Ignixa.OpenEhr.FhirConnect.Resolution;
using static Ignixa.OpenEhr.FhirConnect.Tests.MappingFiles;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>
/// The sub-context composition walk covers each context's models once: what a context reaches when entered nested is
/// computed once and reused by every sub-context that enters it.
/// </summary>
public class CompositionWalkWorkTests
{
    private const int SubContexts = 20;
    private const int ChainLength = 30;

    [Fact]
    public void GivenManySubContextsEnteringOneSharedRootWithALongChain_WhenResolving_ThenEachContextsModelsAreWalkedOnce()
    {
        // C (root) enters S1..S20 (sub); each S enters the shared root T, whose start begins a chain of 30 models.
        var chain = Enumerable.Range(0, ChainLength).Select(i => $"CLUSTER.t{i}").ToArray();
        var sources = new List<FhirConnectSource>
        {
            ModelFile("OBSERVATION.c", string.Concat(Enumerable.Range(1, SubContexts).Select(k => $"- name: s{k}\n  slotContext: S{k}\n"))),
            ModelFile("CLUSTER.s", "- name: enter\n  slotContext: T\n"),
            ContextFile("C", "OBSERVATION.c", ["OBSERVATION.c"], contexts: [.. Enumerable.Range(1, SubContexts).Select(k => $"S{k}")]),
            ContextFile("T", chain[0], chain),
        };
        sources.AddRange(chain.Select((name, i) => ModelFile(name, i + 1 < ChainLength ? $"- name: next\n  slotArchetype: {chain[i + 1]}\n" : string.Empty)));
        sources.AddRange(Enumerable.Range(1, SubContexts).Select(k => ContextFile($"S{k}", "CLUSTER.s", ["CLUSTER.s"], contexts: ["T"], sub: true)));

        var (resolver, issues, contexts) = Resolve(sources);

        issues.ShouldBeEmpty();
        contexts.Count.ShouldBe(SubContexts + 2);

        // Each S walks its one model, T its chain once, C its one model: never T's chain once per S.
        resolver.SlotWalkVisits.ShouldBeLessThanOrEqualTo(SubContexts + ChainLength + 1);
    }

    private static (ContextResolver Resolver, List<FhirConnectIssue> Issues, IReadOnlyDictionary<string, ResolvedContext> Contexts) Resolve(IEnumerable<FhirConnectSource> sources)
    {
        var options = new FhirConnectLoadOptions();
        var issues = new List<FhirConnectIssue>();
        var registry = DocumentRegistry.Build(sources.Select(source => (source.Path, FhirConnectDocumentReader.Read(source, options))), issues);
        var resolver = new ContextResolver(registry, options);
        var contexts = resolver.ResolveAll(issues);
        return (resolver, issues, contexts);
    }
}
