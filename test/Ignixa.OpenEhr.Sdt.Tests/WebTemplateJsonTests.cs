// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Sdt.Tests;

public class WebTemplateJsonTests
{
    private static string Json(WebTemplateNode root, bool indented = false) =>
        WebTemplateJson.Serialize(new WebTemplate("t", "en", ["en"], root), new WebTemplateJsonOptions { Indented = indented });

    private static string Wrap(string tree) =>
        "{\"templateId\":\"t\",\"version\":\"2.3\",\"defaultLanguage\":\"en\",\"languages\":[\"en\"],\"tree\":" + tree + "}";

    private static WebTemplateNode Root(WebTemplateNode? child = null) =>
        new("t", "COMPOSITION", string.Empty, 1, 1)
        {
            Children = child is null ? [] : [child],
        };

    [Fact]
    public void GivenMinimalTemplate_WhenSerialized_ThenOnlyRequiredPropertiesAreWritten() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1))
            .ShouldBe(Wrap("{\"id\":\"t\",\"rmType\":\"COMPOSITION\",\"min\":1,\"max\":1,\"aqlPath\":\"\"}"));

    [Fact]
    public void GivenTemplateHeader_WhenSerialized_ThenHeaderPropertiesComeInSpecOrder()
    {
        var template = new WebTemplate("Vitals.v1", "de", ["de", "en", "fr"], new WebTemplateNode("vitals", "COMPOSITION", string.Empty, 1, 1));

        WebTemplateJson.Serialize(template).ShouldBe(
            "{\"templateId\":\"Vitals.v1\",\"version\":\"2.3\",\"defaultLanguage\":\"de\",\"languages\":[\"de\",\"en\",\"fr\"],"
            + "\"tree\":{\"id\":\"vitals\",\"rmType\":\"COMPOSITION\",\"min\":1,\"max\":1,\"aqlPath\":\"\"}}");
    }

    [Fact]
    public void GivenFullyPopulatedNode_WhenSerialized_ThenPropertiesComeInSpecOrder()
    {
        var node = new WebTemplateNode("body_temperature", "OBSERVATION", "/content[openEHR-EHR-OBSERVATION.body_temperature.v2]", 0, -1)
        {
            Name = "Body temperature",
            LocalizedName = "Body temperature",
            NodeId = "openEHR-EHR-OBSERVATION.body_temperature.v2",
            DependsOn = ["a", "b"],
            LocalizedNames = new Dictionary<string, string> { ["en"] = "Body temperature", ["de"] = "Körpertemperatur" },
            LocalizedDescriptions = new Dictionary<string, string> { ["en"] = "Records temperature" },
            Annotations = new Dictionary<string, string> { ["comment"] = "Use the site that was measured." },
            Children = [new WebTemplateNode("child", "ELEMENT", "/content[openEHR-EHR-OBSERVATION.body_temperature.v2]/data/events/data/items[at0004]", 0, 1)],
            Inputs = [new WebTemplateInput(WebTemplateInputType.Text)],
            InContext = true,
            TermBindings = new Dictionary<string, WebTemplateTermBinding> { ["SNOMED-CT"] = new("[SNOMED-CT::386725007]", "SNOMED-CT") },
            ProportionTypes = ["ratio", "percent"],
            Cardinalities = [new WebTemplateCardinality(1, 2, ["child"])],
        };

        Json(Root(node)).ShouldBe(Wrap(
            "{\"id\":\"t\",\"rmType\":\"COMPOSITION\",\"min\":1,\"max\":1,\"aqlPath\":\"\",\"children\":["
            + "{\"id\":\"body_temperature\",\"name\":\"Body temperature\",\"localizedName\":\"Body temperature\",\"rmType\":\"OBSERVATION\","
            + "\"nodeId\":\"openEHR-EHR-OBSERVATION.body_temperature.v2\",\"min\":0,\"max\":-1,\"dependsOn\":[\"a\",\"b\"],"
            + "\"localizedNames\":{\"en\":\"Body temperature\",\"de\":\"Körpertemperatur\"},"
            + "\"localizedDescriptions\":{\"en\":\"Records temperature\"},"
            + "\"annotations\":{\"comment\":\"Use the site that was measured.\"},"
            + "\"aqlPath\":\"/content[openEHR-EHR-OBSERVATION.body_temperature.v2]\","
            + "\"children\":[{\"id\":\"child\",\"rmType\":\"ELEMENT\",\"min\":0,\"max\":1,"
            + "\"aqlPath\":\"/content[openEHR-EHR-OBSERVATION.body_temperature.v2]/data/events/data/items[at0004]\"}],"
            + "\"inputs\":[{\"type\":\"TEXT\"}],\"inContext\":true,"
            + "\"termBindings\":{\"SNOMED-CT\":{\"value\":\"[SNOMED-CT::386725007]\",\"terminologyId\":\"SNOMED-CT\"}},"
            + "\"proportionTypes\":[\"ratio\",\"percent\"],"
            + "\"cardinalities\":[{\"min\":1,\"max\":2,\"ids\":[\"child\"]}]}]}"));
    }

    [Fact]
    public void GivenEmptyNodeId_WhenSerialized_ThenItIsWrittenAsEmptyString() =>
        Json(Root(new WebTemplateNode("context", "EVENT_CONTEXT", "/context", 1, 1) { NodeId = string.Empty }))
            .ShouldContain("{\"id\":\"context\",\"rmType\":\"EVENT_CONTEXT\",\"nodeId\":\"\",\"min\":1,\"max\":1,\"aqlPath\":\"/context\"}");

    [Fact]
    public void GivenNullNodeId_WhenSerialized_ThenItIsOmitted() =>
        Json(Root(new WebTemplateNode("language", "CODE_PHRASE", "/language", 1, 1)))
            .ShouldContain("{\"id\":\"language\",\"rmType\":\"CODE_PHRASE\",\"min\":1,\"max\":1,\"aqlPath\":\"/language\"}");

    [Fact]
    public void GivenEmptyNameAndMaps_WhenSerialized_ThenTheyAreOmitted() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Name = string.Empty, LocalizedName = string.Empty })
            .ShouldBe(Wrap("{\"id\":\"t\",\"rmType\":\"COMPOSITION\",\"min\":1,\"max\":1,\"aqlPath\":\"\"}"));

    [Fact]
    public void GivenInContextFalse_WhenSerialized_ThenItIsOmitted() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { InContext = false })
            .ShouldNotContain("inContext");

    [Fact]
    public void GivenInputWithEveryMember_WhenSerialized_ThenInputPropertiesComeInSpecOrder()
    {
        var input = new WebTemplateInput(WebTemplateInputType.CodedText)
        {
            Suffix = "code",
            List =
            [
                new WebTemplateInputValue("at0.1")
                {
                    Label = "Axillary",
                    Ordinal = 2,
                    LocalizedLabels = new Dictionary<string, string> { ["en"] = "Axillary", ["de"] = "Axillär" },
                    LocalizedDescriptions = new Dictionary<string, string> { ["en"] = "Armpit" },
                    CurrentStates = ["245", "532"],
                    Validation = new WebTemplateValidation(pattern: "[a-z]+"),
                },
            ],
            ListOpen = true,
            Validation = new WebTemplateValidation(pattern: "x"),
            Terminology = "openehr",
            DefaultValue = WebTemplateScalar.FromText("at0.1"),
        };

        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Inputs = [input] }).ShouldBe(Wrap(
            "{\"id\":\"t\",\"rmType\":\"COMPOSITION\",\"min\":1,\"max\":1,\"aqlPath\":\"\",\"inputs\":["
            + "{\"suffix\":\"code\",\"type\":\"CODED_TEXT\",\"list\":[{\"value\":\"at0.1\",\"label\":\"Axillary\",\"ordinal\":2,"
            + "\"localizedLabels\":{\"en\":\"Axillary\",\"de\":\"Axillär\"},\"localizedDescriptions\":{\"en\":\"Armpit\"},"
            + "\"currentStates\":[\"245\",\"532\"],\"validation\":{\"pattern\":\"[a-z]+\"}}],"
            + "\"listOpen\":true,\"validation\":{\"pattern\":\"x\"},\"terminology\":\"openehr\",\"defaultValue\":\"at0.1\"}]}"));
    }

    [Fact]
    public void GivenInputWithoutOptionalMembers_WhenSerialized_ThenOnlyTypeIsWritten() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Inputs = [new WebTemplateInput(WebTemplateInputType.Text) { ListOpen = false, Suffix = string.Empty }] })
            .ShouldContain("\"inputs\":[{\"type\":\"TEXT\"}]");

    [Theory]
    [InlineData(WebTemplateInputType.Text, "TEXT")]
    [InlineData(WebTemplateInputType.CodedText, "CODED_TEXT")]
    [InlineData(WebTemplateInputType.RealNumber, "DECIMAL")]
    [InlineData(WebTemplateInputType.WholeNumber, "INTEGER")]
    [InlineData(WebTemplateInputType.Boolean, "BOOLEAN")]
    [InlineData(WebTemplateInputType.Date, "DATE")]
    [InlineData(WebTemplateInputType.Time, "TIME")]
    [InlineData(WebTemplateInputType.DateTime, "DATETIME")]
    public void GivenInputType_WhenSerialized_ThenSpecTypeNameIsWritten(WebTemplateInputType type, string expected) =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Inputs = [new WebTemplateInput(type)] })
            .ShouldContain("\"inputs\":[{\"type\":\"" + expected + "\"}]");

    [Fact]
    public void GivenDecimalBounds_WhenSerialized_ThenTheyAlwaysHaveAFractionalPart()
    {
        var range = new WebTemplateInterval(WebTemplateScalar.FromDecimal(0), true, WebTemplateScalar.FromDecimal(1000), true);
        var precision = new WebTemplateInterval(WebTemplateScalar.FromInteger(0), true, WebTemplateScalar.FromInteger(1), true);

        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1)
        {
            Inputs = [new WebTemplateInput(WebTemplateInputType.RealNumber) { Suffix = "magnitude", Validation = new WebTemplateValidation(range, precision) }],
        }).ShouldContain(
            "\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":0.0,\"maxOp\":\"<=\",\"max\":1000.0},"
            + "\"precision\":{\"minOp\":\">=\",\"min\":0,\"maxOp\":\"<=\",\"max\":1}}");
    }

    [Theory]
    [InlineData(37.5, "37.5")]
    [InlineData(-0.5, "-0.5")]
    [InlineData(0.1, "0.1")]
    [InlineData(100, "100.0")]
    [InlineData(-3, "-3.0")]
    [InlineData(0.000001, "1E-06")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1E-05")]
    [InlineData(1.5e-7, "1.5E-07")]
    [InlineData(1e14, "100000000000000.0")]
    [InlineData(1e15, "1000000000000000.0")]
    [InlineData(1e16, "10000000000000000.0")]
    [InlineData(1e17, "1E+17")]
    [InlineData(1.2345678901234568e17, "1.2345678901234568E+17")]
    public void GivenDecimalDefault_WhenSerialized_ThenShortestRoundTripWithFractionIsWritten(double value, string expected) =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1)
        {
            Inputs = [new WebTemplateInput(WebTemplateInputType.RealNumber) { DefaultValue = WebTemplateScalar.FromDecimal(value) }],
        }).ShouldContain("\"defaultValue\":" + expected + "}");

    [Fact]
    public void GivenIntegerAndBooleanDefaults_WhenSerialized_ThenTheyAreWrittenNatively()
    {
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1)
        {
            Inputs =
            [
                new WebTemplateInput(WebTemplateInputType.WholeNumber) { DefaultValue = WebTemplateScalar.FromInteger(-7) },
                new WebTemplateInput(WebTemplateInputType.Boolean) { DefaultValue = WebTemplateScalar.FromBoolean(true) },
            ],
        }).ShouldContain("\"inputs\":[{\"type\":\"INTEGER\",\"defaultValue\":-7},{\"type\":\"BOOLEAN\",\"defaultValue\":true}]");
    }

    [Fact]
    public void GivenExclusiveAndOneSidedBounds_WhenSerialized_ThenOperatorsFollowBoundedness()
    {
        var exclusive = new WebTemplateInterval(WebTemplateScalar.FromInteger(0), false, WebTemplateScalar.FromInteger(10), false);
        var lowerOnly = new WebTemplateInterval(WebTemplateScalar.FromDecimal(36.5), true, null, true);
        var upperOnly = new WebTemplateInterval(null, true, WebTemplateScalar.FromText("2030-01-01"), false);

        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1)
        {
            Inputs =
            [
                new WebTemplateInput(WebTemplateInputType.WholeNumber) { Validation = new WebTemplateValidation(exclusive) },
                new WebTemplateInput(WebTemplateInputType.RealNumber) { Validation = new WebTemplateValidation(lowerOnly) },
                new WebTemplateInput(WebTemplateInputType.Date) { Validation = new WebTemplateValidation(upperOnly, pattern: "yyyy-mm-dd") },
            ],
        }).ShouldContain(
            "\"inputs\":[{\"type\":\"INTEGER\",\"validation\":{\"range\":{\"minOp\":\">\",\"min\":0,\"maxOp\":\"<\",\"max\":10}}},"
            + "{\"type\":\"DECIMAL\",\"validation\":{\"range\":{\"minOp\":\">=\",\"min\":36.5}}},"
            + "{\"type\":\"DATE\",\"validation\":{\"range\":{\"maxOp\":\"<\",\"max\":\"2030-01-01\"},\"pattern\":\"yyyy-mm-dd\"}}]");
    }

    [Fact]
    public void GivenOtherLanguageFirstInSource_WhenSerialized_ThenMapOrderIsPreserved() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1)
        {
            LocalizedNames = new Dictionary<string, string> { ["fr"] = "F", ["de"] = "D", ["en"] = "E" },
        }).ShouldContain("\"localizedNames\":{\"fr\":\"F\",\"de\":\"D\",\"en\":\"E\"}");

    [Fact]
    public void GivenSpecialCharacters_WhenSerialized_ThenOnlyJsonRequiredEscapingIsApplied() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Name = "Größe [x] 'q' \"d\" + <b> \u4F53" })
            .ShouldContain("\"name\":\"Größe [x] 'q' \\\"d\\\" + <b> \u4F53\"");

    [Fact]
    public void GivenIndentedOption_WhenSerialized_ThenOutputUsesTwoSpacesAndLineFeeds() =>
        Json(new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Children = [new WebTemplateNode("c", "ELEMENT", "/c", 0, 1)] }, indented: true)
            .ShouldBe(
                "{\n  \"templateId\": \"t\",\n  \"version\": \"2.3\",\n  \"defaultLanguage\": \"en\",\n  \"languages\": [\n    \"en\"\n  ],\n  \"tree\": {\n"
                + "    \"id\": \"t\",\n    \"rmType\": \"COMPOSITION\",\n    \"min\": 1,\n    \"max\": 1,\n    \"aqlPath\": \"\",\n    \"children\": [\n      {\n"
                + "        \"id\": \"c\",\n        \"rmType\": \"ELEMENT\",\n        \"min\": 0,\n        \"max\": 1,\n        \"aqlPath\": \"/c\"\n      }\n    ]\n  }\n}");

    [Fact]
    public void GivenStreamOverload_WhenSerialized_ThenItWritesTheSameUtf8AsTheStringOverload()
    {
        var template = new WebTemplate("t", "en", ["en"], Root(new WebTemplateNode("grö\u00DFe", "ELEMENT", "/c", 0, 1)));
        using var stream = new MemoryStream();

        WebTemplateJson.Serialize(template, stream);

        Encoding.UTF8.GetString(stream.ToArray()).ShouldBe(WebTemplateJson.Serialize(template));
        stream.ToArray()[0].ShouldBe((byte)'{');
    }

    [Fact]
    public void GivenNullArguments_WhenSerialized_ThenArgumentNullExceptionIsThrown()
    {
        var template = new WebTemplate("t", "en", ["en"], Root());

        Should.Throw<ArgumentNullException>(() => WebTemplateJson.Serialize(null!));
        Should.Throw<ArgumentNullException>(() => WebTemplateJson.Serialize(null!, new MemoryStream()));
        Should.Throw<ArgumentNullException>(() => WebTemplateJson.Serialize(template, (Stream)null!));
    }

    [Fact]
    public void GivenTreeAtTheDepthCapWithNestedInputs_WhenSerialized_ThenItSucceeds()
    {
        var range = new WebTemplateInterval(WebTemplateScalar.FromInteger(0), true, WebTemplateScalar.FromInteger(10), true);
        var input = new WebTemplateInput(WebTemplateInputType.CodedText)
        {
            List = [new WebTemplateInputValue("at1") { Validation = new WebTemplateValidation(range: range) }],
            Validation = new WebTemplateValidation(range: range),
        };
        var node = new WebTemplateNode("leaf", "ELEMENT", "/leaf", 0, 1) { Inputs = [input] };
        const int TreeLevels = 256;
        for (var level = 1; level < TreeLevels; level++)
        {
            node = new WebTemplateNode("n" + level, "ITEM_TREE", "/n", 0, 1) { Children = [node] };
        }

        var json = Json(node);

        json.Count(c => c == '{').ShouldBeGreaterThan(TreeLevels);
        System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions { MaxDepth = 600 }).Dispose();
    }

    [Fact]
    public void GivenLimitEqualToOutputSize_WhenSerialized_ThenItSucceeds()
    {
        var template = LargeTemplate();
        var size = Encoding.UTF8.GetByteCount(WebTemplateJson.Serialize(template));
        size.ShouldBeGreaterThan(64 * 1024);

        Encoding.UTF8.GetByteCount(WebTemplateJson.Serialize(template, new WebTemplateJsonOptions { MaxOutputBytes = size })).ShouldBe(size);

        using var stream = new MemoryStream();
        WebTemplateJson.Serialize(template, stream, new WebTemplateJsonOptions { MaxOutputBytes = size });
        stream.Length.ShouldBe(size);
    }

    [Fact]
    public void GivenLimitOneByteShortOfOutputSize_WhenSerializedToString_ThenOutputLimitIsRefused()
    {
        var template = LargeTemplate();
        var size = Encoding.UTF8.GetByteCount(WebTemplateJson.Serialize(template));

        var exception = Should.Throw<WebTemplateGenerationException>(
            () => WebTemplateJson.Serialize(template, new WebTemplateJsonOptions { MaxOutputBytes = size - 1 }));

        exception.Issue.ShouldBe(new WebTemplateIssue("/", "output-limit", "The web template JSON output limit was exceeded."));
        exception.Message.ShouldBe("The web template JSON output limit was exceeded.");
    }

    [Fact]
    public void GivenLimitOneByteShortOfOutputSize_WhenSerializedToStream_ThenNothingIsWritten()
    {
        var template = LargeTemplate();
        var size = Encoding.UTF8.GetByteCount(WebTemplateJson.Serialize(template));
        using var stream = new MemoryStream();

        var exception = Should.Throw<WebTemplateGenerationException>(
            () => WebTemplateJson.Serialize(template, stream, new WebTemplateJsonOptions { MaxOutputBytes = size - 1 }));

        exception.Issue.Code.ShouldBe("output-limit");
        stream.Length.ShouldBe(0);
    }

    [Fact]
    public void GivenSmallLimit_WhenSerializedToStream_ThenNothingIsWrittenEvenOnTinyOutput()
    {
        var template = new WebTemplate("t", "en", ["en"], Root());
        using var stream = new MemoryStream();

        Should.Throw<WebTemplateGenerationException>(
            () => WebTemplateJson.Serialize(template, stream, new WebTemplateJsonOptions { MaxOutputBytes = 10 }));

        stream.Length.ShouldBe(0);
    }

    // Many wide children, so the document is larger than the writer's internal buffer and the limit
    // is crossed in a later flush, not the first.
    private static WebTemplate LargeTemplate()
    {
        var children = Enumerable.Range(0, 1500)
            .Select(i => new WebTemplateNode("node_" + i, "ELEMENT", "/content[at" + i + "]", 0, 1) { Name = "Größe " + i, NodeId = "at" + i })
            .ToArray();
        return new WebTemplate("t", "en", ["en"], new WebTemplateNode("t", "COMPOSITION", string.Empty, 1, 1) { Children = children });
    }
}
