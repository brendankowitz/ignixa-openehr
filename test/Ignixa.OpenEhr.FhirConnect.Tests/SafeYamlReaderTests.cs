// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.FhirConnect.Loading;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

public class SafeYamlReaderTests
{
    private const string File = "maps/test.yml";

    private static readonly JsonSerializerOptions CompactJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public void GivenContentOverMaxFileBytes_WhenReading_ThenRejectedWithLimitBeforeParsing()
    {
        // Unterminated flow sequence: parsing it would report yaml-syntax, so yaml-limit proves the size check runs first.
        var content = "a: [" + new string('x', 1_048_576);

        var failure = ReadFailure(content);

        failure.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlLimit);
        (failure.File, failure.Line, failure.Column, failure.Pointer).ShouldBe((File, 1, 1, string.Empty));
    }

    [Fact]
    public void GivenMultiByteContentWithinCharLimitButOverByteLimit_WhenReading_ThenRejectedWithLimit()
    {
        // 9 characters, 15 UTF-8 bytes.
        var failure = ReadFailure("a: \u00e9\u00e9\u00e9\u00e9\u00e9\u00e9", new FhirConnectLoadOptions { MaxFileBytes = 10 });

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlLimit);
    }

    [Fact]
    public void GivenNestingDeeperThanMaxDepth_WhenReading_ThenRejectedAtTheFirstTooDeepNode()
    {
        // Root mapping is depth 1, so 64 nested sequences reach depth 65.
        var failure = ReadFailure("a: " + new string('[', 64) + new string(']', 64));

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlLimit);
        (failure.Line, failure.Column).ShouldBe((1, 67));
    }

    [Fact]
    public void GivenNestingExactlyAtMaxDepth_WhenReading_ThenAccepted()
    {
        var result = SafeYamlReader.Read(File, "a: " + new string('[', 63) + new string(']', 63), new FhirConnectLoadOptions());

        result.Failure.ShouldBeNull();
    }

    [Fact]
    public void GivenMoreNodesThanMaxNodes_WhenReading_ThenRejectedWithLimit()
    {
        var yaml = new StringBuilder("items:\n");
        for (var i = 0; i < 100_000; i++)
        {
            yaml.Append("  - 1\n");
        }

        var failure = ReadFailure(yaml.ToString());

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlLimit);
        failure.Line.ShouldBeGreaterThan(99_000);
    }

    [Fact]
    public void GivenBillionLaughsDocument_WhenReading_ThenRejectedAtTheFirstAnchorWithoutExpanding()
    {
        const string yaml = """
            a: &a ["lol","lol","lol","lol","lol","lol","lol","lol","lol"]
            b: &b [*a,*a,*a,*a,*a,*a,*a,*a,*a]
            c: &c [*b,*b,*b,*b,*b,*b,*b,*b,*b]
            d: &d [*c,*c,*c,*c,*c,*c,*c,*c,*c]
            e: &e [*d,*d,*d,*d,*d,*d,*d,*d,*d]
            f: &f [*e,*e,*e,*e,*e,*e,*e,*e,*e]
            g: &g [*f,*f,*f,*f,*f,*f,*f,*f,*f]
            h: &h [*g,*g,*g,*g,*g,*g,*g,*g,*g]
            i: &i [*h,*h,*h,*h,*h,*h,*h,*h,*h]
            """;

        var failure = ReadFailure(yaml);

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
        (failure.Line, failure.Column, failure.Pointer).ShouldBe((1, 4, "/a"));
    }

    [Fact]
    public void GivenAliasWithoutAnchor_WhenReading_ThenRejected()
    {
        var failure = ReadFailure("a: 1\nb: *a\n");

        failure.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        (failure.Line, failure.Column).ShouldBe((2, 4));
    }

    [Theory]
    [InlineData("cmd: !System.Diagnostics.Process notepad.exe")]
    [InlineData("cmd: !!python/object:os.system rm")]
    [InlineData("cmd: !<tag:example.com,2026:x> y")]
    [InlineData("cmd: ! plain")]
    [InlineData("cmd: !System.Diagnostics.Process {FileName: calc}")]
    public void GivenNonCoreTag_WhenReading_ThenRejectedWithoutThrowing(string yaml)
    {
        var failure = ReadFailure(yaml);

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
        (failure.Line, failure.Column, failure.Pointer).ShouldBe((1, 6, "/cmd"));
    }

    [Theory]
    [InlineData("v: !!str 253", "\"253\"")]
    [InlineData("v: !!int \"7\"", "7")]
    [InlineData("v: !!float 1", "1")]
    [InlineData("v: !!bool true", "true")]
    [InlineData("v: !!null ''", "null")]
    [InlineData("v: !!seq [1]", "[1]")]
    [InlineData("v: !!map {a: 1}", "{\"a\":1}")]
    public void GivenCoreTag_WhenReading_ThenValueFollowsTheTag(string yaml, string expectedJson)
    {
        Value(yaml).ShouldBe(expectedJson);
    }

    [Theory]
    [InlineData("v: !!int abc")]
    [InlineData("v: !!bool yes")]
    [InlineData("v: !!map [1]")]
    [InlineData("v: !!seq x")]
    public void GivenCoreTagThatDoesNotFitTheNode_WhenReading_ThenRejectedAsInvalidValue(string yaml)
    {
        ReadFailure(yaml).Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
    }

    [Fact]
    public void GivenDuplicateKey_WhenReading_ThenRejectedAtTheSecondKey()
    {
        var failure = ReadFailure("metadata:\n  name: a\n  name: b\n");

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
        (failure.Line, failure.Column, failure.Pointer).ShouldBe((3, 3, "/metadata/name"));
    }

    [Theory]
    [InlineData("1: x")]
    [InlineData("true: x")]
    [InlineData("~: x")]
    [InlineData("? [a]\n: x")]
    [InlineData("? {a: 1}\n: x")]
    public void GivenNonStringKey_WhenReading_ThenRejected(string yaml)
    {
        ReadFailure(yaml).Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
    }

    [Fact]
    public void GivenQuotedNumericKey_WhenReading_ThenAcceptedAsString()
    {
        Value("v:\n  \"1\": x").ShouldBe("{\"1\":\"x\"}");
    }

    [Fact]
    public void GivenTwoDocuments_WhenReading_ThenRejected()
    {
        var failure = ReadFailure("a: 1\n---\nb: 2\n");

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
        failure.Line.ShouldBe(2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# only a comment\n")]
    [InlineData("---\n")]
    [InlineData("~\n")]
    public void GivenEmptyDocument_WhenReading_ThenRejected(string yaml)
    {
        ReadFailure(yaml).Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
    }

    [Theory]
    [InlineData("a: b: c", 1, 5)]
    [InlineData("a: [1,\n", 2, 1)]
    public void GivenMalformedYaml_WhenReading_ThenSyntaxIssueAtTheParserMark(string yaml, int line, int column)
    {
        var failure = ReadFailure(yaml);

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlSyntax);
        (failure.Line, failure.Column).ShouldBe((line, column));
    }

    [Theory]
    [InlineData("v: \"\\UFFFFFFFF\"")]
    [InlineData("v: \"\\uD800\"")]
    [InlineData("v: \"\\uDC00x\"")]
    public void GivenQuotedScalarWithInvalidUnicodeEscape_WhenReading_ThenSyntaxIssueInsteadOfException(string yaml)
    {
        var failure = ReadFailure(yaml);

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlSyntax);
        failure.Line.ShouldBe(1);
    }

    [Fact]
    public void GivenInvalidUnicodeEscapeOnALaterLineThanThePreviousEvent_WhenReading_ThenPositionedAtTheScanner()
    {
        // The previous complete event (the key 'v') ends on line 1; the bad escape is on line 2.
        var failure = ReadFailure("v:\n  \"ok \\UFFFFFFFF\"\n");

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlSyntax);
        failure.Line.ShouldBe(2);
        failure.Message.ShouldBe("YAML syntax error: invalid escape sequence");
    }

    [Theory]
    [InlineData("v: !<> x", 1)]
    [InlineData("v: !<:> x", 1)]
    [InlineData("v: !<http://[> x", 1)]
    [InlineData("%TAG ! :\n---\nv: !a x", 3)]
    [InlineData("%TAG !e! \n---\nv: !e!x y", 1)]
    public void GivenInvalidTagNameOrTagDirective_WhenReading_ThenUnsupportedInvalidTagIssue(string yaml, int line)
    {
        var failure = ReadFailure(yaml);

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
        failure.Message.ShouldStartWith("invalid tag");
        failure.Line.ShouldBe(line);
    }

    [Theory]
    [InlineData("v: 253", "253")]
    [InlineData("v: \"253\"", "\"253\"")]
    [InlineData("v: '253'", "\"253\"")]
    [InlineData("v: |\n  253\n", "\"253\\n\"")]
    [InlineData("v: >-\n  253\n", "\"253\"")]
    [InlineData("v: -17", "-17")]
    [InlineData("v: +12", "12")]
    [InlineData("v: 007", "7")]
    [InlineData("v: 0o17", "15")]
    [InlineData("v: 0x1F", "31")]
    [InlineData("v: 0x1FFFFFFFFFFFFFFFFF", "590295810358705651711")]
    [InlineData("v: 0o777777777777777777777777", "4722366482869645213695")]
    [InlineData("v: 0xFFFFFFFFFFFFFFFFFFFFFFFF", "79228162514264337593543950335")]
    [InlineData("v: 5e-1", "0.5")]
    [InlineData("v: 0", "0")]
    [InlineData("v: 0.00", "0.00")]
    [InlineData("v: -0.0", "0.0")]
    [InlineData("v: 0.0e1", "0")]
    [InlineData("v: 0e-3", "0.000")]
    [InlineData("v: +0.50", "0.50")]
    [InlineData("v: 1.5e1", "15")]
    [InlineData("v: 1.25e-26", "0.0000000000000000000000000125")]
    [InlineData("v: 1.10", "1.10")]
    [InlineData("v: .5", "0.5")]
    [InlineData("v: 1.", "1")]
    [InlineData("v: 2e3", "2000")]
    [InlineData("v: true", "true")]
    [InlineData("v: False", "false")]
    [InlineData("v: TRUE", "true")]
    [InlineData("v: null", "null")]
    [InlineData("v: ~", "null")]
    [InlineData("v:", "null")]
    [InlineData("v: yes", "\"yes\"")]
    [InlineData("v: on", "\"on\"")]
    [InlineData("v: 1_000", "\"1_000\"")]
    [InlineData("v: 2026-12-03", "\"2026-12-03\"")]
    [InlineData("v: 1.0.0", "\"1.0.0\"")]
    [InlineData("v: fhir->openehr # trailing comment", "\"fhir->openehr\"")]
    public void GivenScalar_WhenReading_ThenTypedByYamlCoreSchema(string yaml, string expectedJson)
    {
        Value(yaml).ShouldBe(expectedJson);
    }

    [Theory]
    [InlineData("v: .inf")]
    [InlineData("v: -.Inf")]
    [InlineData("v: .NaN")]
    [InlineData("v: 0x1000000000000000000000000")]
    [InlineData("v: 1e-30")]
    [InlineData("v: 1.25e-27")]
    [InlineData("v: 0.12345678901234567890123456789012")]
    [InlineData("v: 1.000000000000000000000000000000001")]
    [InlineData("v: 99999999999999999999999999999e0")]
    public void GivenNumberWithoutJsonRepresentation_WhenReading_ThenRejectedAsInvalidValue(string yaml)
    {
        var failure = ReadFailure(yaml);

        failure.Code.ShouldBe(FhirConnectIssueCodes.InvalidValue);
        failure.Pointer.ShouldBe("/v");
    }

    [Fact]
    public void GivenNestedDocument_WhenReading_ThenEveryNodeHasItsKeyAndValuePosition()
    {
        const string yaml = """
            a:
              b: ~
              c:
                - x
              d:
            """;

        var document = SafeYamlReader.Read(File, yaml, new FhirConnectLoadOptions()).Document!;

        document.Positions.Find(string.Empty).ShouldBe(new NodePosition(null, new TextPosition(1, 1)));
        document.Positions.Find("/a").ShouldBe(new NodePosition(new TextPosition(1, 1), new TextPosition(2, 3)));
        document.Positions.Find("/a/b").ShouldBe(new NodePosition(new TextPosition(2, 3), new TextPosition(2, 6)));
        document.Positions.Find("/a/c/0").ShouldBe(new NodePosition(null, new TextPosition(4, 7)));
        document.Positions.Find("/a/d").ShouldNotBeNull().Key.ShouldBe(new TextPosition(5, 3));
        ((JsonObject)document.Root["a"]!).ContainsKey("d").ShouldBeTrue();
    }

    [Fact]
    public void GivenKeyWithPointerSpecialCharacters_WhenReading_ThenPointerIsEscaped()
    {
        var document = SafeYamlReader.Read(File, "\"a/b~c\": 1", new FhirConnectLoadOptions()).Document!;

        document.Positions.Find("/a~1b~0c").ShouldNotBeNull();
    }

    [Fact]
    public void GivenVeryLongKeyOverManyChildren_WhenReading_ThenAllocationStaysBoundedAndPositionsAreCorrect()
    {
        // An explicit key (YAML limits implicit keys to 1024 characters) of 200 KB over 2,000 items:
        // materializing one pointer string per node would allocate about 800 MB.
        var key = new string('k', 200_000);
        var yaml = $"? {key}\n: [{string.Join(",", Enumerable.Repeat("1", 2_000))}]\n";
        SafeYamlReader.Read(File, "warm: up", new FhirConnectLoadOptions());

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = SafeYamlReader.Read(File, yaml, new FhirConnectLoadOptions());
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.ShouldBeLessThan(32L * 1024 * 1024);
        var positions = result.Document.ShouldNotBeNull().Positions;
        positions.Find("/" + key).ShouldBe(new NodePosition(new TextPosition(1, 3), new TextPosition(2, 3)));
        positions.Find("/" + key + "/1999").ShouldBe(new NodePosition(null, new TextPosition(2, 4 + (2 * 1_999))));
    }

    [Fact]
    public void GivenVeryLongKeyFailingInsideItsSubtree_WhenReading_ThenThePointerIsRenderedOnlyForTheIssue()
    {
        var key = new string('k', 200_000);
        var items = string.Join(",", Enumerable.Repeat("1", 2_000));

        var failure = ReadFailure($"? {key}\n: [{items}, &a 2]\n");

        failure.Code.ShouldBe(FhirConnectIssueCodes.YamlUnsupported);
        failure.Pointer.ShouldBe("/" + key + "/2000");
        (failure.Line, failure.Column).ShouldBe((2, 4 + (2 * 2_000) + 1));
    }

    private static FhirConnectIssue ReadFailure(string yaml, FhirConnectLoadOptions? options = null)
    {
        var result = SafeYamlReader.Read(File, yaml, options ?? new FhirConnectLoadOptions());

        result.Document.ShouldBeNull();
        var failure = result.Failure.ShouldNotBeNull();
        failure.Severity.ShouldBe(FhirConnectIssueSeverity.Fatal);
        failure.File.ShouldBe(File);
        return failure;
    }

    private static string Value(string yaml)
    {
        var result = SafeYamlReader.Read(File, yaml, new FhirConnectLoadOptions());

        result.Failure.ShouldBeNull();
        var value = result.Document!.Root["v"];
        return value is null ? "null" : value.ToJsonString(CompactJson);
    }
}
