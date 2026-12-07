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

    [Fact]
    public void GivenALongChainOfRootContextsEndingAtAComposition_WhenResolving_ThenCachedPathsStayLinearAndTheRenderedPathIsCapped()
    {
        // S (sub, under C) enters R1; each Rk enters R(k+1); the last reaches a COMPOSITION through a deeper model.
        const int Chain = 200;
        var sources = new List<FhirConnectSource>
        {
            ModelFile("OBSERVATION.c", "- name: s\n  slotContext: S\n"),
            ModelFile("CLUSTER.s", "- name: enter\n  slotContext: R1\n"),
            ModelFile("CLUSTER.deep", "- name: comp\n  slotArchetype: COMPOSITION.k\n"),
            ModelFile("COMPOSITION.k", string.Empty),
            ContextFile("C", "OBSERVATION.c", ["OBSERVATION.c"], contexts: ["S"]),
            ContextFile("S", "CLUSTER.s", ["CLUSTER.s"], contexts: ["R1"], sub: true),
        };
        for (var k = 1; k <= Chain; k++)
        {
            var model = $"CLUSTER.r{k}";
            var last = k == Chain;
            sources.Add(ModelFile(model, last ? "- name: deeper\n  slotArchetype: CLUSTER.deep\n" : $"- name: next\n  slotContext: R{k + 1}\n"));
            sources.Add(last
                ? ContextFile($"R{k}", model, [model, "CLUSTER.deep", "COMPOSITION.k"])
                : ContextFile($"R{k}", model, [model], contexts: [$"R{k + 1}"]));
        }

        var (resolver, issues, _) = Resolve(sources);

        // Each cached reach links to the reach of the context it enters and keeps only its own two steps and a short tail,
        // so retained path text grows with the chain (about 76 characters per context), not its square (about 676,000 here).
        resolver.RetainedReachPathChars.ShouldBeLessThanOrEqualTo(Chain * 128L);
        var issue = issues.Single(i => i.Code == FhirConnectIssueCodes.ContextRule);
        issue.Message.Length.ShouldBeLessThanOrEqualTo(4_096);
        issue.Message.ShouldContain("CLUSTER.s -> context 'R1' -> CLUSTER.r1");
        issue.Message.ShouldContain("...");
        issue.Message.ShouldEndWith("CLUSTER.deep -> COMPOSITION.k");
    }

    [Fact]
    public void GivenAChainOfModelsEachWithAForbiddenCompositionSlot_WhenResolving_ThenEveryViolationIsReportedCappedAndPathWorkIsLinear()
    {
        // One sub-context S whose start begins a chain m1 -> m2 -> ... -> m2000; every model also slots a COMPOSITION.
        const int Models = 2_000;
        var chain = Enumerable.Range(1, Models).Select(i => $"CLUSTER.m{i}").ToArray();
        var sources = new List<FhirConnectSource>
        {
            ModelFile("OBSERVATION.c", "- name: s\n  slotContext: S\n"),
            ModelFile("COMPOSITION.k", string.Empty),
            ContextFile("C", "OBSERVATION.c", ["OBSERVATION.c"], contexts: ["S"]),
            ContextFile("S", chain[0], [.. chain, "COMPOSITION.k"], sub: true),
        };
        sources.AddRange(chain.Select((name, i) => ModelFile(
            name,
            (i + 1 < Models ? $"- name: next\n  slotArchetype: {chain[i + 1]}\n" : string.Empty) + "- name: comp\n  slotArchetype: COMPOSITION.k\n")));
        var options = new FhirConnectLoadOptions();
        var reads = sources.Select(source => (source.Path, FhirConnectDocumentReader.Read(source, options))).ToList();
        var issues = new List<FhirConnectIssue>();
        var registry = DocumentRegistry.Build(reads, issues);

        var before = GC.GetAllocatedBytesForCurrentThread();
        new ContextResolver(registry, options).ResolveAll(issues);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var violations = issues.Where(issue => issue.Code == FhirConnectIssueCodes.ContextRule).ToList();
        violations.Count.ShouldBe(Models);
        violations.ShouldAllBe(issue => issue.Message.Length <= 4_096);
        violations[^1].Message.ShouldContain("...");
        violations[^1].Message.ShouldContain("through CLUSTER.m1 -> CLUSTER.m2 -> CLUSTER.m3 -> ");
        violations[^1].Message.ShouldEndWith("CLUSTER.m1998 -> CLUSTER.m1999 -> CLUSTER.m2000 -> COMPOSITION.k");

        // Linear work allocates about 6 KB per violation (mostly the issue and its bounded message); rebuilding the path
        // prefix for each violation needs about Models^2 / 2 (two million) path nodes here, over 90 MB.
        allocated.ShouldBeLessThan(Models * 12_288L);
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
