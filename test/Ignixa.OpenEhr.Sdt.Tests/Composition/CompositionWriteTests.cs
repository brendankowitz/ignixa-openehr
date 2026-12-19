// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Rm;
using static Ignixa.OpenEhr.Sdt.Tests.Compositions.CompositionHarness;

namespace Ignixa.OpenEhr.Sdt.Tests.Compositions;

/// <summary>Writing typed compositions through the public formats: exact documents, refusals, limits and concurrency.</summary>
public class CompositionWriteTests
{
    private const string Root = "minimal_observation.en.v1";

    /// <summary>The STRUCTURED form of <see cref="CompositionReadTests.ObservationFlat"/>, every segment explicit.</summary>
    private const string ObservationStructured = $$"""
        {
          "{{Root}}": {
            "category": [{ "|code": "433", "|value": "event", "|terminology": "openehr" }],
            "language": [{ "|code": "en", "|terminology": "ISO_639-1" }],
            "territory": [{ "|code": "UY", "|terminology": "ISO_3166-1" }],
            "composer": [{ "|name": "Dr. House" }],
            "context": [{ "start_time": ["2021-10-16T15:16:16.166-03:00"], "setting": [{ "|code": "225", "|value": "home", "|terminology": "openehr" }] }],
            "minimal:0": [{
              "language": [{ "|code": "en", "|terminology": "ISO_639-1" }],
              "encoding": [{ "|code": "UTF-8", "|terminology": "IANA_character-sets" }],
              "time": ["2021-09-22T22:06:22.359-03:00"],
              "text": ["first value"],
              "history_origin": ["2021-09-22T22:06:22.352-03:00"]
            }]
          }
        }
        """;

    private static WebTemplate Observation => Template(OptFixtures.MinimalObservation);

    private static Rm.Composition ObservationComposition => Parse(CompositionReadTests.ObservationCanonical);

    [Fact]
    public void GivenACanonicalComposition_WhenWrittenAsFlat_ThenExactlyTheHandWrittenFields() =>
        Normalize(WriteFlat(Observation, ObservationComposition)).ShouldBe(Normalize(CompositionReadTests.ObservationFlat));

    [Fact]
    public void GivenACanonicalComposition_WhenWrittenAsStructured_ThenExactlyTheGroupedOccurrences() =>
        Normalize(WriteStructured(Observation, ObservationComposition)).ShouldBe(Normalize(ObservationStructured));

    [Fact]
    public void GivenBothWrittenShapes_WhenRead_ThenEachRestoresTheCanonicalComposition()
    {
        Canonical(ReadFlat(Observation, WriteFlat(Observation, ObservationComposition)).Accepted()).ShouldBe(CompositionReadTests.ObservationCanonical.Trim());
        Canonical(ReadStructured(Observation, WriteStructured(Observation, ObservationComposition)).Accepted()).ShouldBe(CompositionReadTests.ObservationCanonical.Trim());
    }

    [Fact]
    public void GivenAnEventCompositionWithoutContext_WhenWritten_ThenUnrepresentableWithNoOutput()
    {
        Rm.Composition composition = ObservationComposition;
        composition.Context = null;

        WriteRefusal(Observation, composition).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/context"));
        WriteRefusal(Observation, composition, structured: true).ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/context"));
    }

    [Fact]
    public void GivenACompositionOfAnotherTemplate_WhenWritten_ThenTemplateMismatch()
    {
        Rm.Composition composition = ObservationComposition;
        composition.ArchetypeDetails!.TemplateId = new TemplateId { Value = "another" };

        WriteRefusal(Observation, composition).ShouldBe(Issue("template-mismatch", "Template identity mismatch."));
    }

    [Fact]
    public void GivenACyclicGraph_WhenWritten_ThenCycle()
    {
        Rm.Composition composition = ObservationComposition;
        var cluster = new Cluster { ArchetypeNodeId = "at9999", Name = new DvText { Value = "Loop" } };
        cluster.Items = [cluster];
        Tree(composition).Items!.Add(cluster);

        WriteRefusal(Observation, composition).ShouldBe(Issue("cycle", "Cyclic RM graph."));
    }

    [Theory]
    [InlineData("name", false)]
    [InlineData("name", true)]
    [InlineData("rm_version", false)]
    [InlineData("rm_version", true)]
    public void GivenIdentityTextWithAnUnpairedSurrogate_WhenWritten_ThenUnrepresentableAsAWriteRefusal(string member, bool structured)
    {
        Rm.Composition composition = ObservationComposition;
        var observation = (Observation)composition.Content![0];
        if (member == "name")
        {
            observation.Name = new DvText { Value = "Minimal \uD800" };
        }
        else
        {
            observation.ArchetypeDetails!.RmVersion = "1.0.\uD800";
        }

        WriteRefusal(Observation, composition, structured).Code.ShouldBe("unrepresentable");
    }

    [Fact]
    public void GivenAHugeNameAndASmallTextLimit_WhenWritten_ThenTextLimitBeforeTheNameIsSerialized()
    {
        Rm.Composition composition = ObservationComposition;
        ((Observation)composition.Content![0]).Name = new DvText { Value = new string('x', 4_000_000) };
        var options = new SdtFormatOptions { MaxTextCharacters = 10_000 };
        WriteRefusal(Observation, composition, options: options);

        long before = GC.GetAllocatedBytesForCurrentThread();
        SdtIssue refusal = WriteRefusal(Observation, composition, options: options);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        refusal.ShouldBe(new SdtIssue("/", "text-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
        allocated.ShouldBeLessThan(512 * 1024, "the 8 MB name must not be copied or serialized before it is charged");
    }

    [Fact]
    public void GivenOccurrencesAtGrowingDepth_WhenWritten_ThenAllocationGrowsLinearlyWithOccurrencesTimesDepth()
    {
        long shallow = Allocation(depth: 4, leaves: 1000);
        long deep = Allocation(depth: 32, leaves: 1000);
        long wide = Allocation(depth: 32, leaves: 2000);

        ((double)wide / deep).ShouldBeLessThan(2.1, "linear in occurrences");
        ((deep - shallow) / (28.0 * 1000)).ShouldBeLessThan(220, "bytes per level per occurrence: RM paths are not rendered for every element");

        static long Allocation(int depth, int leaves)
        {
            WebTemplate template = NestedClusters.Template(depth);
            Rm.Composition composition = NestedClusters.Composition(template, leaves);
            var options = new SdtFormatOptions { MaxWorkUnits = int.MaxValue };
            Flat.Write(composition, template, Options(options));
            long before = GC.GetAllocatedBytesForCurrentThread();
            Flat.Write(composition, template, Options(options));
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenANullFlavourOutsideTheOpenEhrSet_WhenWritten_ThenUnrepresentableAtItsRmPathWithNoFragment(bool structured)
    {
        Rm.Composition composition = ObservationComposition;
        var element = (Element)Tree(composition).Items![0];
        element.Value = null;
        element.NullFlavour = new DvCodedText { Value = "other", DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = "999" } };

        WriteRefusal(Observation, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/events[0]/data/items[0]/null_flavour"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAFragmentWithNoCanonicalForm_WhenWritten_ThenUnrepresentableAtTheInnermostMemberItsFieldsCouldNotCarry(bool structured)
    {
        Rm.Composition composition = ObservationComposition;
        Tree(composition).Name = new DvText { Value = "Tree \uD800" };

        WriteRefusal(Observation, composition, structured)
            .ShouldBe(Issue("unrepresentable", "No lossless field representation.", "/content[0]/data/events[0]/data"));
    }

    [Fact]
    public void GivenAnIntervalBoundWithAStatus_WhenWrittenAsStructured_ThenItsBareValueTakesTheValueCarrierAndReadsBack()
    {
        WebTemplate allTypes = Template(OptFixtures.AllTypes);
        Rm.Composition composition = Parse(Text("cnf-compositions/query/all_types.composition.json"));
        DvCount lower = Reachable(composition).OfType<DvInterval<DvOrdered>>().Select(interval => interval.Lower).OfType<DvCount>().First();
        lower.MagnitudeStatus = "<=";

        string structured = WriteStructured(allTypes, composition);

        structured.ShouldContain("\"lower\":[{\"|value\":", Case.Sensitive);
        Canonical(ReadStructured(allTypes, structured).Accepted()).ShouldBe(Canonical(composition));
        Canonical(ReadFlat(allTypes, WriteFlat(allTypes, composition)).Accepted()).ShouldBe(Canonical(composition));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenAnOccurrenceOfAnAbstractStructuralNode_WhenWritten_ThenItIsItsTypedFragmentNotFieldsReadingRefuses(bool structured)
    {
        WebTemplate template = WebTemplateGenerator.Generate(OptFixtures.Parse(OptXml.Composition(OptXml.Root(
            "ADMIN_ENTRY",
            "openEHR-EHR-ADMIN_ENTRY.sdt_abstract.v1",
            OptXml.Single("data", OptXml.Complex("ITEM_TREE", "at0001", OptXml.Multiple("items", OptXml.Complex("ITEM", "at0002", upper: null)), lower: 1), 1, 1),
            OptXml.Term("at0000", "Admin") + OptXml.Term("at0001", "Tree") + OptXml.Term("at0002", "Item")))));
        string item = NestedClusters.Key(template, template.Tree.SelfAndDescendants().First(node => node.RmType == "ITEM"));
        Rm.Composition composition = ReadFlat(template, $$"""
            {
              "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "Silvia Blake", "ctx/time": "2021-01-01T10:00:00Z",
              "{{template.Tree.Id}}/category|code": "433", "{{template.Tree.Id}}/category|value": "event", "{{template.Tree.Id}}/category|terminology": "openehr",
              "{{item}}|raw": { "_type": "ELEMENT", "archetype_node_id": "at0002", "name": { "_type": "DV_TEXT", "value": "Item" } }
            }
            """).Accepted();

        string written = structured ? WriteStructured(template, composition) : WriteFlat(template, composition);

        Canonical((structured ? ReadStructured(template, written) : ReadFlat(template, written)).Accepted()).ShouldBe(Canonical(composition));
        written.ShouldContain("|raw", Case.Sensitive);
    }

    [Fact]
    public void GivenAMissingMandatoryAttribute_WhenWritten_ThenMissingRequiredAtItsRmPath()
    {
        Rm.Composition composition = ObservationComposition;
        composition.Territory = null;

        WriteRefusal(Observation, composition).ShouldBe(Issue("missing-required", "Required field missing.", "/territory"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenTheOutputLimit_WhenExactlyTheDocumentsSize_ThenWrittenAndWhenOneByteLess_ThenOutputLimitWithNoOutput(bool structured)
    {
        string written = structured ? WriteStructured(Observation, ObservationComposition) : WriteFlat(Observation, ObservationComposition);
        int need = Encoding.UTF8.GetByteCount(written);

        string exact = structured
            ? WriteStructured(Observation, ObservationComposition, new SdtFormatOptions { MaxOutputBytes = need })
            : WriteFlat(Observation, ObservationComposition, new SdtFormatOptions { MaxOutputBytes = need });
        exact.ShouldBe(written);
        WriteRefusal(Observation, ObservationComposition, structured, new SdtFormatOptions { MaxOutputBytes = need - 1 })
            .ShouldBe(new SdtIssue("/", "output-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenTheInputLimit_WhenExactlyTheDocumentsSize_ThenWrittenAndReadBackAndWhenOneByteLess_ThenOutputLimit(bool structured)
    {
        // A written document must be one the reader accepts with the same options, its size included.
        string written = structured ? WriteStructured(Observation, ObservationComposition) : WriteFlat(Observation, ObservationComposition);
        int need = Encoding.UTF8.GetByteCount(written);
        var exact = new SdtFormatOptions { MaxInputBytes = need };

        string atLimit = structured ? WriteStructured(Observation, ObservationComposition, exact) : WriteFlat(Observation, ObservationComposition, exact);

        atLimit.ShouldBe(written);
        Canonical((structured ? ReadStructured(Observation, atLimit, exact) : ReadFlat(Observation, atLimit, exact)).Accepted()).ShouldBe(Canonical(ObservationComposition));
        WriteRefusal(Observation, ObservationComposition, structured, new SdtFormatOptions { MaxInputBytes = need - 1 })
            .ShouldBe(new SdtIssue("/", "output-limit", "Format limit exceeded.", SdtIssueSeverity.Error, SdtIssueKind.Limit));
    }

    [Fact]
    public void GivenAnEmptySection_WhenWritten_ThenItsNameMarksItPresentAndReadingRestoresIt()
    {
        WebTemplate template = Template(OptFixtures.ClinicalContentValidation);
        Rm.Composition composition = ReadFlat(template, """
            {
              "ctx/language": "en", "ctx/territory": "US", "ctx/composer_name": "Silvia Blake", "ctx/time": "2021-01-01T10:00:00Z",
              "clinical_content_validation/category|code": "433", "clinical_content_validation/category|value": "event", "clinical_content_validation/category|terminology": "openehr",
              "clinical_content_validation/validation_section_test:0/_name": "Validation section test"
            }
            """).Accepted();
        ((Section)composition.Content![0]).Items.ShouldBeNull();

        string flat = WriteFlat(template, composition);

        Keys(flat).ShouldContain("clinical_content_validation/validation_section_test:0/_name");
        Canonical(ReadFlat(template, flat).Accepted()).ShouldBe(Canonical(composition));
    }

    [Fact]
    public void GivenOneFormatInstanceUsedConcurrently_WhenWritten_ThenEveryDocumentIsIndependentAndEqual()
    {
        WebTemplate template = Observation;
        string expected = WriteFlat(template, ObservationComposition);
        string[] results = new string[64];

        Parallel.For(0, results.Length, index => results[index] = Flat.Write(ObservationComposition, template).GetRawText());

        results.ShouldAllBe(json => json == expected);
    }

    [Fact]
    public void GivenAWrittenDocument_WhenTheCompositionChangesAfterwards_ThenTheDocumentIsUnaffected()
    {
        Rm.Composition composition = ObservationComposition;
        JsonElement written = Flat.Write(composition, Observation, Options());

        composition.Composer = new PartyIdentified { Name = "Changed" };

        written.GetProperty($"{Root}/composer|name").GetString().ShouldBe("Dr. House");
    }

    internal static string[] Keys(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateObject().Select(property => property.Name)];
    }

    private static ItemTree Tree(Rm.Composition composition) => (ItemTree)((Observation)composition.Content![0]).Data!.Events![0].Data!;

    /// <summary>Every RM object reachable from <paramref name="root"/> through registered attributes.</summary>
    private static IEnumerable<object> Reachable(object root)
    {
        var pending = new Stack<object>([root]);
        while (pending.TryPop(out object? current))
        {
            yield return current;
            if (!RmTypeRegistry.TryGetByClrType(current.GetType(), out RmTypeInfo? info))
            {
                continue;
            }

            foreach (RmAttributeInfo attribute in info.Attributes)
            {
                object? member = attribute.Get(current);
                IEnumerable<object> items = member switch
                {
                    null or string => [],
                    System.Collections.IList list => list.OfType<object>(),
                    _ when member.GetType().IsValueType => [],
                    _ => [member],
                };
                foreach (object item in items)
                {
                    pending.Push(item);
                }
            }
        }
    }
}
