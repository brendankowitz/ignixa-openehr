// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>
/// The CNF gate's inventory (design section 8, gates 1 and 2): the committed manifest is reconciled against the vendor
/// source tree, not the copies in the test output, every candidate is paired with its OPT by template id and pinned
/// hash, and every refusal is pinned with the content that causes it (decision 3).
/// </summary>
public class CnfManifestTests
{
    private static readonly string[] CandidateRoots = ["compositions", "data_load/compositions", "query/data_load/compositions"];

    private static readonly CnfManifest Inventory = CnfManifest.Load();

    [Fact]
    public void GivenTheVendorSourceTree_WhenTheCandidateRootsAreListed_ThenEveryJsonFileIsACandidateOrANamedNegative()
    {
        string vendor = VendorPath(Inventory.Vendor);
        string[] onDisk = [.. CandidateRoots
            .SelectMany(root => Directory.EnumerateFiles(Path.Combine(vendor, root), "*.json", root == "compositions" ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly))
            .Select(file => Path.GetRelativePath(vendor, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

        onDisk.ShouldBe([.. Inventory.Candidates.Select(c => c.Source).Concat(Inventory.Negatives.Select(n => n.Source)).Order(StringComparer.Ordinal)]);
        Inventory.Candidates.Select(c => c.Source).ShouldBeUnique();
    }

    [Fact]
    public void GivenTheManifest_ThenItHas31CandidatesByRootAndTwoMalformedAndOneMissingOptNegative()
    {
        Inventory.Candidates.Count.ShouldBe(31);
        Inventory.Roots.Select(root => (root.Path, root.Candidates)).ShouldBe(
            [("compositions/CANONICAL_JSON", 7), ("compositions/valid", 1), ("data_load/compositions", 3), ("query/data_load/compositions", 20)]);
        Inventory.Roots.Select(root => Inventory.Candidates.Count(c => c.Source.StartsWith(root.Path + "/", StringComparison.Ordinal) && !c.Source[(root.Path.Length + 1)..].Contains('/', StringComparison.Ordinal)))
            .ShouldBe(Inventory.Roots.Select(root => root.Candidates));
        Inventory.Negatives.Select(n => n.Kind).ShouldBe(["missing-opt", "malformed", "malformed"]);
    }

    [Fact]
    public void GivenTheVendorFilesOutsideTheCandidateRoots_ThenNoneIsAComposition()
    {
        string vendor = VendorPath(Inventory.Vendor);
        var others = Directory.EnumerateFiles(vendor, "*.json", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(vendor, file).Replace('\\', '/'))
            .Where(file => !CandidateRoots.Any(root => file.StartsWith(root + "/", StringComparison.Ordinal)))
            .ToArray();

        others.Length.ShouldBe(34);
        others.Select(file => JsonNode.Parse(File.ReadAllText(Path.Combine(vendor, file)))!["_type"]!.GetValue<string>()).Distinct().Order(StringComparer.Ordinal)
            .ShouldBe(["CONTRIBUTION", "EHR_STATUS"]);
    }

    [Fact]
    public void GivenEveryCandidate_WhenPaired_ThenTheCopyIsTheVendorFileAndItsTemplateIdIsTheOnePinned()
    {
        string vendor = VendorPath(Inventory.Vendor);
        foreach (CnfCandidate candidate in Inventory.Candidates)
        {
            byte[] source = File.ReadAllBytes(Path.Combine(vendor, candidate.Source));
            File.ReadAllBytes(Output(CnfManifest.OutputPath(candidate.Source))).ShouldBe(source, candidate.Source);
            JsonNode.Parse(source)!["archetype_details"]!["template_id"]!["value"]!.GetValue<string>().ShouldBe(candidate.TemplateId, candidate.Source);
        }
    }

    [Fact]
    public void GivenEveryPairedOpt_ThenItsBytesHaveThePinnedHashAndItDeclaresAndGeneratesTheCandidateTemplateId()
    {
        string templates = VendorPath(Inventory.Templates);
        foreach (CnfCandidate candidate in Inventory.Candidates)
        {
            foreach ((string opt, string sha256) in (candidate.Variants ?? []).Select(v => (v.Opt, v.OptSha256)).Prepend((candidate.Opt, candidate.OptSha256)))
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(templates, opt));
                Convert.ToHexStringLower(SHA256.HashData(bytes)).ShouldBe(sha256, opt);
                File.ReadAllBytes(Output("cnf/valid_templates/" + opt)).ShouldBe(bytes, opt);
                OptFixtures.Load("cnf/valid_templates/" + opt).TemplateId.ShouldBe(candidate.TemplateId, opt);
                Template("cnf/valid_templates/" + opt).TemplateId.ShouldBe(candidate.TemplateId, opt);
            }
        }
    }

    [Fact]
    public void GivenATemplateIdThatSeveralOptsDeclare_ThenTheCandidateNamesThemAllAndPairsTheFirstInPathOrder()
    {
        var declared = OptTemplateIds();
        foreach (CnfCandidate candidate in Inventory.Candidates)
        {
            string[] declaring = [.. declared.Where(entry => entry.TemplateId == candidate.TemplateId).Select(entry => entry.Opt).Order(StringComparer.Ordinal)];

            declaring.ShouldBe([.. (candidate.Variants ?? []).Select(v => v.Opt).Append(candidate.Opt).Order(StringComparer.Ordinal)], candidate.Source);
            candidate.Opt.ShouldBe(declaring[0], candidate.Source);
        }

        Inventory.Candidates.Count(candidate => candidate.Variants is { Count: > 0 }).ShouldBe(9);
    }

    [Fact]
    public void GivenTheNegatives_ThenTheMalformedAreNoJsonAndNoOptDeclaresTheMissingTemplateId()
    {
        string vendor = VendorPath(Inventory.Vendor);
        var declared = OptTemplateIds();
        foreach (CnfNegative negative in Inventory.Negatives)
        {
            string text = File.ReadAllText(Path.Combine(vendor, negative.Source));
            if (negative.Kind == "malformed")
            {
                Should.Throw<JsonException>(() => JsonDocument.Parse(text).Dispose(), negative.Source);
            }
            else
            {
                negative.Kind.ShouldBe("missing-opt");
                JsonNode.Parse(text)!["archetype_details"]!["template_id"]!["value"]!.GetValue<string>().ShouldBe(negative.TemplateId);
                declared.ShouldNotContain(entry => entry.TemplateId == negative.TemplateId);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Variants))]
    public void GivenADuplicateIdCandidate_WhenRoundTrippedAgainstItsVariantOpt_ThenCanonicalJsonIsEqualInBothShapes(string composition, string opt)
    {
        CnfRoundTripTests.RoundTrip(composition, opt, structured: false).ShouldBe("ok raw=3");
        CnfRoundTripTests.RoundTrip(composition, opt, structured: true).ShouldBe("ok raw=3");
    }

    public static TheoryData<string, string> Variants()
    {
        var data = new TheoryData<string, string>();
        foreach (CnfCandidate candidate in Inventory.Candidates)
        {
            foreach (CnfVariant variant in candidate.Variants ?? [])
            {
                data.Add(CnfManifest.OutputName(candidate.Source), variant.Opt);
            }
        }

        return data;
    }

    [Fact]
    public void GivenTheRefusedCandidates_ThenOnlyTheClinicalContentFixtureIsRefusedWithThePinnedCodeAndRouteInBothShapes()
    {
        CnfCandidate[] refused = [.. Inventory.Candidates.Where(candidate => candidate.Refusal is not null)];

        refused.Select(candidate => candidate.Source).ShouldBe(["compositions/CANONICAL_JSON/clinical_content_validation__full.json"]);
        foreach (CnfCandidate candidate in Inventory.Candidates)
        {
            string name = CnfManifest.OutputName(candidate.Source);
            foreach (bool structured in new[] { false, true })
            {
                string outcome = CnfRoundTripTests.RoundTrip(name, candidate.Opt, structured);
                if (candidate.Refusal is { } refusal)
                {
                    outcome.ShouldBe($"write {refusal.Code} {refusal.Path}", name);
                }
                else
                {
                    outcome.ShouldStartWith("ok raw=", Case.Sensitive, name);
                }
            }
        }
    }

    [Fact]
    public void GivenARefusalCause_ThenTheFixtureHoldsTheCitedValueAndTheOptHoldsTheCitedAlternativeAtTheCitedLine()
    {
        foreach (CnfCandidate candidate in Inventory.Candidates.Where(candidate => candidate.Refusal is not null))
        {
            JsonNode fixture = JsonNode.Parse(Text(CnfManifest.OutputPath(candidate.Source)))!;
            string[] optLines = File.ReadAllLines(Output(candidate.OptFile));
            WebTemplate template = Template(candidate.OptFile);

            foreach (CnfRefusalCause cause in candidate.Refusal!.Causes)
            {
                At(fixture, cause.Pointer).GetValue<string>().ShouldBe(cause.Value, cause.Pointer);
                if (cause.Kind == "item-node-id")
                {
                    optLines[cause.OptLine - 1].Trim().ShouldBe($"<node_id>{cause.OptValue}</node_id>", cause.Pointer);
                    cause.OptValue.ShouldNotBe(cause.Value);
                    template.Tree.SelfAndDescendants().ShouldContain(node => node.NodeId == cause.OptValue, cause.Pointer);
                    continue;
                }

                optLines[cause.OptLine - 1].Trim().ShouldBe($"<value>{cause.OptValue}</value>", cause.Pointer);
                optLines[cause.OptLine - 2].Trim().ShouldBe("<archetype_id>", cause.Pointer);
                template.Tree.Children.ShouldContain(child => child.NodeId == cause.OptValue, cause.Pointer);
                switch (cause.Kind)
                {
                    case "node-id":
                        cause.OptValue.ShouldNotBe(cause.Value);
                        template.Tree.SelfAndDescendants().ShouldNotContain(node => node.NodeId == cause.Value, cause.Pointer);
                        break;
                    case "list-order":
                        cause.OptValue.ShouldBe(cause.Value);
                        break;
                    default:
                        throw new ShouldAssertException($"Unknown cause kind '{cause.Kind}'.");
                }
            }
        }
    }

    [Fact]
    public void GivenTheClinicalContentFixture_WhenEachCauseIsWrittenAlone_ThenEachRefusesAndWithoutThemAllItRoundTrips()
    {
        CnfCandidate candidate = Inventory.Candidates.Single(c => c.Refusal is not null);
        WebTemplate template = Template(candidate.OptFile);
        Rm.Composition Fixture() => Parse(Text(CnfManifest.OutputPath(candidate.Source)));
        int[] defects = [.. candidate.Refusal!.Causes.Where(cause => cause.Kind == "node-id").Select(cause => Entry(cause.Pointer))];
        CnfRefusalCause item = candidate.Refusal.Causes.Single(cause => cause.Kind == "item-node-id");
        int ordered = Entry(candidate.Refusal.Causes.Single(cause => cause.Kind == "list-order").Pointer);

        // Each wrong node id refuses on its own, at its own position.
        foreach (int defect in defects)
        {
            Rm.Composition alone = Fixture();
            alone.Content = [alone.Content![defect]];
            WriteRefusal(template, alone).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]"));
            WriteRefusal(template, alone, structured: true).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]"));
        }

        Rm.Composition otherElement = Fixture();
        otherElement.Content = [otherElement.Content![Entry(item.Pointer)]];
        WriteRefusal(template, otherElement).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/item"));
        WriteRefusal(template, otherElement, structured: true).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/item"));

        // The entry with the wrong element stays, with the element the OPT names.
        Rm.Composition WithTheOptsElement()
        {
            Rm.Composition fixture = Fixture();
            ((ItemSingle)((Evaluation)fixture.Content![Entry(item.Pointer)]).Data!).Item!.ArchetypeNodeId = item.OptValue;
            return fixture;
        }

        // Without the wrong node ids the list order alone still refuses at the out-of-order entry.
        Rm.Composition withoutDefects = WithTheOptsElement();
        withoutDefects.Content = [.. withoutDefects.Content!.Where((_, index) => !defects.Contains(index))];
        WriteRefusal(template, withoutDefects).ShouldBe(Issue("unrepresentable", "No lossless field representation.", $"/content[{ordered}]"));

        // In template order the rest round trips with equal canonical JSON in both shapes.
        Rm.Composition inTemplateOrder = WithTheOptsElement();
        string[] routeOrder = [.. template.Tree.Children.Select(child => child.NodeId ?? string.Empty)];
        inTemplateOrder.Content = [.. inTemplateOrder.Content!.Where((_, index) => !defects.Contains(index)).OrderBy(entry => Array.IndexOf(routeOrder, entry.ArchetypeNodeId))];
        Canonical(ReadFlat(template, WriteFlat(template, inTemplateOrder)).Accepted()).ShouldBe(Canonical(inTemplateOrder));
        Canonical(ReadStructured(template, WriteStructured(template, inTemplateOrder)).Accepted()).ShouldBe(Canonical(inTemplateOrder));
    }

    private static int Entry(string pointer) => int.Parse(pointer.Split('/')[2], System.Globalization.CultureInfo.InvariantCulture);

    private static JsonNode At(JsonNode node, string pointer) =>
        pointer.Split('/', StringSplitOptions.RemoveEmptyEntries).Aggregate(node, (current, part) =>
            current is JsonArray array ? array[int.Parse(part, System.Globalization.CultureInfo.InvariantCulture)]! : current[part]!);

    private static (string Opt, string TemplateId)[] OptTemplateIds()
    {
        string templates = VendorPath(Inventory.Templates);
        return [.. Directory.EnumerateFiles(templates, "*.opt", SearchOption.AllDirectories)
            .Select(file => (
                Path.GetRelativePath(templates, file).Replace('\\', '/'),
                XDocument.Load(file).Root!.Elements().Single(element => element.Name.LocalName == "template_id").Elements().Single(element => element.Name.LocalName == "value").Value))];
    }

    private static string VendorPath(string relative) => Path.Combine([CnfManifest.RepositoryRoot(), .. relative.Split('/')]);

    private static string Output(string relative) => Path.Combine([AppContext.BaseDirectory, .. relative.Split('/')]);
}
