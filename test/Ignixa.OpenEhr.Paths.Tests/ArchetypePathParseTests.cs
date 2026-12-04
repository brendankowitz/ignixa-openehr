// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths.Tests;

public class ArchetypePathParseTests
{
    [Fact]
    public void GivenSlash_WhenParsing_ThenRootAbsolutePathWithNoSegments()
    {
        var path = Parsed("/");

        path.Text.ShouldBe("/");
        path.IsAbsolute.ShouldBeTrue();
        path.IsRoot.ShouldBeTrue();
        path.Segments.ShouldBeEmpty();
        path.ToString().ShouldBe("/");
    }

    [Fact]
    public void GivenAbsolutePathWithIdPredicates_WhenParsing_ThenSegmentsAndSpansAreZeroBasedOffsets()
    {
        const string text = "/content[openEHR-EHR-OBSERVATION.blood_pressure.v1]/data[at0001]/events[at0006]";

        var path = Parsed(text);

        path.IsAbsolute.ShouldBeTrue();
        path.IsRoot.ShouldBeFalse();
        path.Segments.Select(s => s.Attribute).ShouldBe(["content", "data", "events"]);
        path.Segments.Select(s => s.NodeId!.Value).ShouldBe(["openEHR-EHR-OBSERVATION.blood_pressure.v1", "at0001", "at0006"]);
        path.Segments.Select(s => s.Span).ShouldBe([new ArchetypePathSpan(1, 50), new ArchetypePathSpan(52, 12), new ArchetypePathSpan(65, 14)]);
        path.Segments.Select(s => s.NodeId!.Span).ShouldBe([new ArchetypePathSpan(9, 41), new ArchetypePathSpan(57, 6), new ArchetypePathSpan(72, 6)]);
        path.Segments.ShouldAllBe(s => !s.IsParent && s.Name == null && s.Position == null && s.Predicates.Length == 1);
        path.Segments[2].Span.End.ShouldBe(text.Length);
    }

    [Theory]
    [InlineData("org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1")]
    [InlineData("org.openehr::openEHR-EHR-OBSERVATION.blood_pressure.v1.0.2")]
    [InlineData("openehr::openEHR-EHR-CLUSTER.device-details.v1")]
    [InlineData("com.example-1.my_ns::openEHR-EHR-OBSERVATION.blood_pressure.v2")]
    [InlineData("org.openehr::openEHR-EHR-COMPOSITION.encounter.v1")]
    [InlineData("openEHR-EHR-OBSERVATION.blood_pressure.v1.0.2")]
    [InlineData("at0001")]
    [InlineData("at0001.1.2")]
    [InlineData("id5")]
    [InlineData("id1.1")]
    public void GivenNodeIdPredicate_WhenParsing_ThenValueIsVerbatimIncludingNamespace(string nodeId)
    {
        var path = Parsed($"/content[{nodeId}]");

        var predicate = path.Segments.ShouldHaveSingleItem().Predicates.ShouldHaveSingleItem().ShouldBeOfType<NodeIdPredicate>();
        predicate.Value.ShouldBe(nodeId);
        predicate.Span.ShouldBe(new ArchetypePathSpan(9, nodeId.Length));
        path.Segments[0].NodeId.ShouldBeSameAs(predicate);
    }

    [Fact]
    public void GivenNameValuePredicate_WhenParsing_ThenValueAndSpanCoverTheComparison()
    {
        var path = Parsed("/items[name/value='Systolic']");

        var name = path.Segments.ShouldHaveSingleItem().Name.ShouldNotBeNull();
        name.Value.ShouldBe("Systolic");
        name.Span.ShouldBe(new ArchetypePathSpan(7, 21));
        path.Segments[0].NodeId.ShouldBeNull();
    }

    [Fact]
    public void GivenDoubleQuotedNameWithEscapes_WhenParsing_ThenValueIsUnescaped()
    {
        var path = Parsed("/items[name/value=\"It's \\\"x\\\" \\\\ y\"]");

        path.Segments[0].Name!.Value.ShouldBe("It's \"x\" \\ y");
    }

    [Fact]
    public void GivenSingleQuotedNameWithEscapedQuote_WhenParsing_ThenValueIsUnescaped()
    {
        var path = Parsed("/items[name/value='O\\'Brien']");

        path.Segments[0].Name!.Value.ShouldBe("O'Brien");
    }

    [Theory]
    [InlineData("/items[at0004,'Systolic']", 14)]
    [InlineData("/items[at0004, 'Systolic']", 15)]
    [InlineData("/items[ at0004 ,\t'Systolic' ]", 17)]
    public void GivenAtCodeNameShorthand_WhenParsing_ThenNodeIdThenNamePredicate(string text, int nameStart)
    {
        var segment = Parsed(text).Segments.ShouldHaveSingleItem();

        segment.Predicates.Length.ShouldBe(2);
        segment.Predicates[0].ShouldBeSameAs(segment.NodeId);
        segment.Predicates[1].ShouldBeSameAs(segment.Name);
        segment.NodeId!.Value.ShouldBe("at0004");
        segment.Name!.Value.ShouldBe("Systolic");
        segment.Name.Span.ShouldBe(new ArchetypePathSpan(nameStart, 10));
        segment.Span.End.ShouldBe(text.Length);
    }

    [Theory]
    [InlineData("/items[at0004 and name/value='Systolic']")]
    [InlineData("/items[at0004 AND name/value='Systolic']")]
    [InlineData("/items[name/value='Systolic' and at0004]")]
    [InlineData("/items[at0004][name/value='Systolic']")]
    public void GivenNodeIdAndNameCombined_WhenParsing_ThenBothPredicatesInSourceOrder(string text)
    {
        var segment = Parsed(text).Segments.ShouldHaveSingleItem();

        segment.NodeId!.Value.ShouldBe("at0004");
        segment.Name!.Value.ShouldBe("Systolic");
        segment.Predicates.Length.ShouldBe(2);
        var nodeIdFirst = text.IndexOf("at0004", StringComparison.Ordinal) < text.IndexOf("name", StringComparison.Ordinal);
        segment.Predicates[0].ShouldBeSameAs(nodeIdFirst ? segment.NodeId : segment.Name);
    }

    [Fact]
    public void GivenPathDelimitersInsideQuotedName_WhenParsing_ThenTheyAreLiteralText()
    {
        const string text = "/items[at0001,\"a/b]['c'], and x\"][2]";

        var segment = Parsed(text).Segments.ShouldHaveSingleItem();

        segment.Name!.Value.ShouldBe("a/b]['c'], and x");
        segment.Name.Span.ShouldBe(new ArchetypePathSpan(14, 18));
        segment.Position!.Value.ShouldBe(2);
        segment.Position.Span.ShouldBe(new ArchetypePathSpan(34, 1));
    }

    [Theory]
    [InlineData("/events[2]", 2, 8)]
    [InlineData("/events[ 12 ]", 12, 9)]
    [InlineData("/events[007]", 7, 8)]
    [InlineData("/events[2147483647]", int.MaxValue, 8)]
    public void GivenPositionPredicate_WhenParsing_ThenOneBasedValueIsParsedInvariantly(string text, int expected, int start)
    {
        var position = Parsed(text).Segments.ShouldHaveSingleItem().Position.ShouldNotBeNull();

        position.Value.ShouldBe(expected);
        position.Span.Start.ShouldBe(start);
    }

    [Fact]
    public void GivenNodeIdThenPosition_WhenParsing_ThenPositionIsLastPredicate()
    {
        var segment = Parsed("/events[at0006][3]").Segments.ShouldHaveSingleItem();

        segment.Predicates.Length.ShouldBe(2);
        segment.Predicates[^1].ShouldBeSameAs(segment.Position);
        segment.Position!.Value.ShouldBe(3);
        segment.NodeId!.Value.ShouldBe("at0006");
        segment.Span.ShouldBe(new ArchetypePathSpan(1, 17));
    }

    [Fact]
    public void GivenRelativePath_WhenParsing_ThenNotAbsolute()
    {
        var path = Parsed("data[at0001]/events");

        path.IsAbsolute.ShouldBeFalse();
        path.IsRoot.ShouldBeFalse();
        path.Segments.Select(s => s.Attribute).ShouldBe(["data", "events"]);
        path.Segments[0].Span.ShouldBe(new ArchetypePathSpan(0, 12));
    }

    [Fact]
    public void GivenParentSteps_WhenParsing_ThenParentSegmentsAreExplicit()
    {
        var path = Parsed("../../items[at0001]");

        path.IsAbsolute.ShouldBeFalse();
        path.Segments.Length.ShouldBe(3);
        path.Segments[0].IsParent.ShouldBeTrue();
        path.Segments[0].Attribute.ShouldBeNull();
        path.Segments[0].Predicates.ShouldBeEmpty();
        path.Segments[0].Span.ShouldBe(new ArchetypePathSpan(0, 2));
        path.Segments[1].IsParent.ShouldBeTrue();
        path.Segments[1].Span.ShouldBe(new ArchetypePathSpan(3, 2));
        path.Segments[2].IsParent.ShouldBeFalse();
        path.Segments[2].Attribute.ShouldBe("items");
    }

    [Theory]
    [InlineData("..")]
    [InlineData("/data/..")]
    [InlineData("/..")]
    public void GivenParentStepAnywhere_WhenParsing_ThenItIsAccepted(string text)
    {
        Parsed(text).Segments[^1].IsParent.ShouldBeTrue();
    }

    [Fact]
    public void GivenPathOfMaxLength_WhenParsing_ThenSucceeds()
    {
        var text = "/" + new string('a', ArchetypePath.MaxLength - 1);

        Parsed(text).Segments.ShouldHaveSingleItem().Attribute!.Length.ShouldBe(ArchetypePath.MaxLength - 1);
    }

    [Fact]
    public void GivenNull_WhenParsing_ThenArgumentNullException()
    {
        Should.Throw<ArgumentNullException>(() => ArchetypePath.Parse(null!));
        Should.Throw<ArgumentNullException>(() => ArchetypePath.TryParse(null!, out _));
    }

    [Fact]
    public void GivenValidAndInvalidText_WhenTryParsing_ThenResultMatchesParse()
    {
        ArchetypePath.TryParse("/data[at0001]", out var valid).ShouldBeTrue();
        valid.ShouldNotBeNull().Text.ShouldBe("/data[at0001]");

        ArchetypePath.TryParse("/data[", out var invalid).ShouldBeFalse();
        invalid.ShouldBeNull();
    }

    [Theory]
    [InlineData("", ArchetypePathIssueKind.Syntax, 0, 0)]
    [InlineData(" /data", ArchetypePathIssueKind.Syntax, 0, 1)]
    [InlineData("/data/", ArchetypePathIssueKind.Syntax, 5, 1)]
    [InlineData("//data", ArchetypePathIssueKind.Unsupported, 0, 2)]
    [InlineData("/data//events", ArchetypePathIssueKind.Unsupported, 5, 2)]
    [InlineData("/da-ta", ArchetypePathIssueKind.Syntax, 3, 1)]
    [InlineData("/data events", ArchetypePathIssueKind.Syntax, 5, 1)]
    [InlineData("/1data", ArchetypePathIssueKind.Syntax, 1, 1)]
    [InlineData("/.", ArchetypePathIssueKind.Syntax, 1, 1)]
    [InlineData("/...", ArchetypePathIssueKind.Syntax, 1, 1)]
    [InlineData("/..[at0001]", ArchetypePathIssueKind.Syntax, 3, 1)]
    [InlineData("/data[at0001", ArchetypePathIssueKind.Syntax, 5, 1)]
    [InlineData("/data[at0001 ", ArchetypePathIssueKind.Syntax, 5, 1)]
    [InlineData("/data[]", ArchetypePathIssueKind.Syntax, 5, 2)]
    [InlineData("/data[ ]", ArchetypePathIssueKind.Syntax, 5, 3)]
    [InlineData("/data[at0001]x", ArchetypePathIssueKind.Syntax, 13, 1)]
    [InlineData("/data[at0001,'x", ArchetypePathIssueKind.Syntax, 13, 2)]
    [InlineData("/data[name/value='a\\q']", ArchetypePathIssueKind.Syntax, 19, 2)]
    [InlineData("/data[name/value='a\\", ArchetypePathIssueKind.Syntax, 17, 3)]
    [InlineData("/data['x']", ArchetypePathIssueKind.Syntax, 6, 3)]
    [InlineData("/data[name/value=x]", ArchetypePathIssueKind.Syntax, 17, 1)]
    [InlineData("/data[name/value=]", ArchetypePathIssueKind.Syntax, 17, 1)]
    [InlineData("/data[foo]", ArchetypePathIssueKind.Syntax, 6, 3)]
    [InlineData("/data[at]", ArchetypePathIssueKind.Syntax, 6, 2)]
    [InlineData("/data[at0001.]", ArchetypePathIssueKind.Syntax, 6, 7)]
    [InlineData("/data[openEHR-EHR-OBSERVATION]", ArchetypePathIssueKind.Syntax, 6, 23)]
    [InlineData("/data[::openEHR-EHR-OBSERVATION.x.v1]", ArchetypePathIssueKind.Syntax, 6, 30)]
    [InlineData("/data[org.openehr:openEHR-EHR-OBSERVATION.x.v1]", ArchetypePathIssueKind.Syntax, 6, 40)]
    [InlineData("/data[org..openehr::openEHR-EHR-OBSERVATION.x.v1]", ArchetypePathIssueKind.Syntax, 6, 42)]
    [InlineData("/data[1org::openEHR-EHR-OBSERVATION.x.v1]", ArchetypePathIssueKind.Syntax, 6, 34)]
    [InlineData("/data[at0001,]", ArchetypePathIssueKind.Syntax, 13, 1)]
    [InlineData("/data[at0001,at0002]", ArchetypePathIssueKind.Syntax, 13, 6)]
    [InlineData("/data[name/value='x','y']", ArchetypePathIssueKind.Syntax, 20, 1)]
    [InlineData("/data[at0001 and]", ArchetypePathIssueKind.Syntax, 16, 1)]
    [InlineData("/data[at0001 at0002]", ArchetypePathIssueKind.Syntax, 13, 6)]
    [InlineData("/data[and]", ArchetypePathIssueKind.Syntax, 6, 3)]
    [InlineData("/data[0]", ArchetypePathIssueKind.Syntax, 6, 1)]
    [InlineData("/data[2147483648]", ArchetypePathIssueKind.Syntax, 6, 10)]
    [InlineData("/data[\u0662]", ArchetypePathIssueKind.Syntax, 6, 1)]
    [InlineData("/data[-1]", ArchetypePathIssueKind.Syntax, 6, 2)]
    [InlineData("/data[$param]", ArchetypePathIssueKind.Unsupported, 6, 6)]
    [InlineData("/data[value/magnitude>5]", ArchetypePathIssueKind.Unsupported, 6, 15)]
    [InlineData("/data[name/value!='x']", ArchetypePathIssueKind.Unsupported, 16, 2)]
    [InlineData("/data[name/value=='x']", ArchetypePathIssueKind.Unsupported, 16, 2)]
    [InlineData("/data[at0001='x']", ArchetypePathIssueKind.Unsupported, 12, 1)]
    [InlineData("/data[at0001 or at0002]", ArchetypePathIssueKind.Unsupported, 13, 2)]
    [InlineData("/data[not at0001]", ArchetypePathIssueKind.Unsupported, 6, 3)]
    [InlineData("/data[at0001][at0002]", ArchetypePathIssueKind.Conflict, 14, 6)]
    [InlineData("/data[at0001 and at0002]", ArchetypePathIssueKind.Conflict, 17, 6)]
    [InlineData("/data[name/value='a'][name/value='b']", ArchetypePathIssueKind.Conflict, 22, 14)]
    [InlineData("/data[at0001,'a' and name/value='b']", ArchetypePathIssueKind.Conflict, 21, 14)]
    [InlineData("/data[2][3]", ArchetypePathIssueKind.Conflict, 9, 1)]
    [InlineData("/data[2][at0001]", ArchetypePathIssueKind.Conflict, 9, 6)]
    [InlineData("/data[at0001 and 2]", ArchetypePathIssueKind.Conflict, 17, 1)]
    [InlineData("/data[2 and at0001]", ArchetypePathIssueKind.Conflict, 8, 3)]
    [InlineData("/data[2,'x']", ArchetypePathIssueKind.Conflict, 7, 1)]
    public void GivenInvalidPath_WhenParsing_ThenSingleIssueAtExactOffset(string text, ArchetypePathIssueKind kind, int start, int length)
    {
        var result = ArchetypePath.Parse(text);

        result.IsSuccess.ShouldBeFalse();
        result.Path.ShouldBeNull();
        var issue = result.Issues.ShouldHaveSingleItem();
        issue.Kind.ShouldBe(kind);
        issue.Span.ShouldBe(new ArchetypePathSpan(start, length));
        issue.Message.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void GivenPathLongerThanMaxLength_WhenParsing_ThenLimitExceededAtTheFirstExtraCharacter()
    {
        var text = "/" + new string('a', ArchetypePath.MaxLength);

        var issue = ArchetypePath.Parse(text).Issues.ShouldHaveSingleItem();

        issue.Kind.ShouldBe(ArchetypePathIssueKind.LimitExceeded);
        issue.Span.ShouldBe(new ArchetypePathSpan(ArchetypePath.MaxLength, 1));
    }

    private static ArchetypePath Parsed(string text)
    {
        var result = ArchetypePath.Parse(text);
        result.Issues.ShouldBeEmpty(string.Join("; ", result.Issues));
        result.IsSuccess.ShouldBeTrue();
        return result.Path!;
    }
}
